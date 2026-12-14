using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace WebX
{
    internal static class StorePackage
    {
        // SHA-256 of the production publisher SPKI. Never accept the test key.
        // https://chromium.googlesource.com/chromium/src/+/main/components/crx_file/crx_verifier.cc
        const string Publisher = "Yffypr/PdM0Lwf4kl8ybBCVMZY958hRTkoZ+qDZjZ88=";
        const int MaxHeader = 4 * 1024 * 1024;
        const int MaxZip = 128 * 1024 * 1024;

        static InvalidDataException Invalid()
        {
            return new InvalidDataException("WebX couldn’t verify the Chrome Web Store package. Nothing was installed.");
        }

        internal static string Verify(string crxFile, string expectedId, string zipDestination)
        {
            // Keep the input locked against writes from verification through copying.
            using (var file = new FileStream(crxFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                string key;
                try { key = Authenticate(file, expectedId, Publisher); }
                catch (EndOfStreamException) { throw Invalid(); }
                catch (CryptographicException) { throw Invalid(); }
                catch (ArgumentException) { throw Invalid(); }
                using (var zip = new FileStream(zipDestination, FileMode.CreateNew, FileAccess.Write))
                    file.CopyTo(zip);
                return key;
            }
        }

        // https://chromium.googlesource.com/chromium/src/+/main/components/crx_file/crx3.proto
        static string Authenticate(Stream file, string expectedId, string publisher)
        {
            using (var input = new BinaryReader(file, Encoding.UTF8, true))
            {
                if (input.ReadUInt32() != 0x34327243 || input.ReadUInt32() != 3) throw Invalid();
                int length = input.ReadInt32();
                long payload = file.Length - 12 - length;
                if (length < 1 || length > MaxHeader || payload < 22 || payload > MaxZip) throw Invalid();
                var header = input.ReadBytes(length);
                var archive = file.Position;
                if (input.ReadUInt32() != 0x04034b50) throw Invalid();
                file.Position = archive;

                byte[] signed = null;
                var proofs = new List<Field>();
                foreach (var field in Fields(header))
                {
                    if (field.Tag == 10000 && signed == null) signed = field.Value;
                    else if ((field.Tag == 2 || field.Tag == 3) && field.Value.Length <= 4096 && proofs.Count < 16)
                        proofs.Add(field);
                    else if (field.Tag != 4) throw Invalid(); // External file metadata is never extracted.
                }

                // SignedData is a single bytes field holding the 16-byte extension ID.
                if (signed == null || signed.Length != 18 || signed[0] != 10 || signed[1] != 16 ||
                    Id(signed, 2) != expectedId) throw Invalid();
                byte[] digest = Digest(file, signed);
                bool trusted = false;
                string developer = null;
                foreach (var proof in proofs)
                {
                    byte[] key = null, signature = null;
                    foreach (var part in Fields(proof.Value))
                    {
                        if (part.Tag == 1 && key == null) key = part.Value;
                        else if (part.Tag == 2 && signature == null) signature = part.Value;
                        else throw Invalid();
                    }
                    if (key == null || signature == null || !Check(proof.Tag, key, digest, signature)) throw Invalid();
                    byte[] fingerprint;
                    using (var sha = SHA256.Create()) fingerprint = sha.ComputeHash(key);
                    if (Convert.ToBase64String(fingerprint) == publisher) trusted = true;
                    else if (Id(fingerprint, 0) == expectedId) developer = Convert.ToBase64String(key);
                }
                if (!trusted || developer == null) throw Invalid();
                file.Position = archive;
                return developer;
            }
        }

        static string Id(byte[] data, int start)
        {
            var id = new StringBuilder(32);
            for (int i = start; i < start + 16; i++)
            {
                id.Append((char)('a' + (data[i] >> 4)));
                id.Append((char)('a' + (data[i] & 15)));
            }
            return id.ToString();
        }

        static byte[] Digest(Stream file, byte[] signed)
        {
            using (var sha = SHA256.Create())
            {
                var context = Encoding.ASCII.GetBytes("CRX3 SignedData\0");
                sha.TransformBlock(context,0,context.Length,null,0);
                sha.TransformBlock(BitConverter.GetBytes(signed.Length),0,4,null,0);
                sha.TransformBlock(signed,0,signed.Length,null,0);
                var buf = new byte[65536];
                int n;
                while ((n = file.Read(buf,0,buf.Length)) > 0) sha.TransformBlock(buf,0,n,null,0);
                sha.TransformFinalBlock(buf,0,0);
                return sha.Hash;
            }
        }

        sealed class Field
        {
            internal int Tag;
            internal byte[] Value;
        }

        // All fields in CRX3 are length-delimited. Limit both count and size.
        static IEnumerable<Field> Fields(byte[] data)
        {
            int count = 0, pos = 0;
            while (pos < data.Length)
            {
                int tag = VarInt(data, ref pos), size = VarInt(data, ref pos);
                if (++count > 24 || (tag & 7) != 2 || size > data.Length - pos) throw Invalid();
                var value = new byte[size];
                Buffer.BlockCopy(data, pos, value, 0, size);
                pos += size;
                yield return new Field { Tag = tag >> 3, Value = value };
            }
        }

        static int VarInt(byte[] data, ref int pos)
        {
            int n = 0;
            for (int shift = 0; shift <= 28; shift += 7)
            {
                if (pos == data.Length) throw Invalid();
                int b = data[pos++];
                if (shift == 28 && b > 7) throw Invalid();
                n |= (b & 127) << shift;
                if (b < 128) return n;
            }
            throw Invalid();
        }

        // .NET Framework's CNG types need RSA parameters and fixed-width P-256
        // coordinates/signatures. Read only the two DER forms used in CRX3.
        static bool Check(int algorithm, byte[] spki, byte[] hash, byte[] signature)
        {
            var key = new Der(spki).Sequence();
            string oid = Convert.ToBase64String(key.Read(0x30));
            byte[] bits = key.Read(3);
            if (!key.Done || bits.Length < 2 || bits[0] != 0) throw Invalid();
            if (algorithm == 2)
            {
                if (oid != "BgkqhkiG9w0BAQEFAA==") throw Invalid(); // rsaEncryption + NULL
                var rsa = new Der(bits.Skip(1).ToArray()).Sequence();
                byte[] modulus = rsa.Integer(), exponent = rsa.Integer();
                if (!rsa.Done || modulus.Length < 128 || modulus.Length > 1024 ||
                    exponent.Length > 4 || signature.Length != modulus.Length) throw Invalid();
                using (var verifier = new RSACng())
                {
                    verifier.ImportParameters(new RSAParameters { Modulus = modulus, Exponent = exponent });
                    return verifier.VerifyHash(hash, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
            }
            if (oid != "BgcqhkjOPQIBBggqhkjOPQMBBw==" || bits.Length != 66 || bits[1] != 4) throw Invalid();
            var point = new byte[72];
            Buffer.BlockCopy(Encoding.ASCII.GetBytes("ECS1"),0,point,0,4);
            point[4] = 32;
            Buffer.BlockCopy(bits,2,point,8,64);
            var pair = new Der(signature).Sequence();
            var raw = new byte[64];
            for (int end = 32; end <= 64; end += 32)
            {
                var component = pair.Integer();
                if (component.Length > 32) throw Invalid();
                Buffer.BlockCopy(component,0,raw,end-component.Length,component.Length);
            }
            if (!pair.Done) throw Invalid();
            using (var publicKey = CngKey.Import(point,CngKeyBlobFormat.EccPublicBlob))
            using (var verifier = new ECDsaCng(publicKey)) return verifier.VerifyHash(hash,raw);
        }

        sealed class Der
        {
            readonly byte[] bytes;
            int cursor;
            internal Der(byte[] data) { bytes = data; }
            internal bool Done { get { return cursor == bytes.Length; } }
            int Next() { if (Done) throw Invalid(); return bytes[cursor++]; }

            internal byte[] Read(int tag)
            {
                if (Next() != tag) throw Invalid();
                int length = Next();
                if (length >= 128)
                {
                    int octets = length - 128;
                    if (octets != 1 && octets != 2) throw Invalid();
                    length = octets == 1 ? Next() : (Next() << 8) | Next();
                    if (length < (octets == 1 ? 128 : 256)) throw Invalid();
                }
                if (length > bytes.Length - cursor) throw Invalid();
                byte[] value = new byte[length];
                Buffer.BlockCopy(bytes,cursor,value,0,length);
                cursor += length;
                return value;
            }

            internal Der Sequence()
            {
                var sequence = new Der(Read(0x30));
                if (!Done) throw Invalid();
                return sequence;
            }

            internal byte[] Integer()
            {
                byte[] value = Read(2);
                if (value.Length == 0 || value[0] >= 128) throw Invalid();
                if (value[0] != 0) return value;
                if (value.Length == 1 || value[1] < 128) throw Invalid();
                return value.Skip(1).ToArray();
            }
        }
    }
}
