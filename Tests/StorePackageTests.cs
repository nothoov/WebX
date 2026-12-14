using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using WebX;

internal static class StorePackageTests
{
    static int checks;
    static byte[] Join(params byte[][] parts) { return parts.SelectMany(p => p).ToArray(); }
    static byte[] Bytes(params byte[] value) { return value; }
    static byte[] Hash(byte[] value) { using (var sha = SHA256.Create()) return sha.ComputeHash(value); }
    static void Check(bool ok) { if (!ok) throw new Exception("Store package check failed: "+(checks+1)); checks++; }

    static byte[] Var(int n)
    {
        return n < 128 ? Bytes((byte)n) : Join(Bytes((byte)(128 | n & 127)), Var(n >> 7));
    }

    static byte[] Field(int tag, byte[] value)
    {
        return Join(Var(tag * 8 + 2), Var(value.Length), value);
    }

    static byte[] Der(byte tag, byte[] value)
    {
        int n = value.Length;
        var len = n < 128 ? Bytes((byte)n) : n < 256 ? Bytes(129,(byte)n) : Bytes(130,(byte)(n>>8),(byte)n);
        return Join(Bytes(tag),len,value);
    }

    static byte[] Unsigned(byte[] n)
    {
        var value = n.SkipWhile(b => b == 0).ToArray();
        return Der(2,value[0] >= 128 ? Join(Bytes(0),value) : value);
    }

    static byte[] Spki(string algorithm, byte[] key)
    {
        return Der(48,Join(Der(48,Convert.FromBase64String(algorithm)),Der(3,Join(Bytes(0),key))));
    }

    static byte[] FileBytes(byte[] header, byte[] zip)
    {
        return Join(Encoding.ASCII.GetBytes("Cr24"), BitConverter.GetBytes(3),BitConverter.GetBytes(header.Length),header,zip);
    }

    static void Reject(string dir, byte[] file, string id)
    {
        string input = Path.Combine(dir,"test.crx"), output = Path.Combine(dir,"test.zip");
        File.WriteAllBytes(input,file);
        try
        {
            StorePackage.Verify(input,id,output);
            throw new Exception("Accepted an untrusted CRX.");
        }
        catch (InvalidDataException) { Check(!File.Exists(output)); }
        finally { File.Delete(input); }
    }

    static void Fixture(string dir)
    {
        using (var developer = new RSACng(2048))
        using (var publisher = new ECDsaCng(256))
        {
            var rsa = developer.ExportParameters(false);
            var devKey = Spki("BgkqhkiG9w0BAQEFAA==", Der(48,Join(Unsigned(rsa.Modulus),Unsigned(rsa.Exponent))));
            var point = publisher.Key.Export(CngKeyBlobFormat.EccPublicBlob).Skip(8).ToArray();
            var storeKey = Spki("BgcqhkjOPQIBBggqhkjOPQMBBw==",Join(Bytes(4),point));
            var identity = Hash(devKey).Take(16).ToArray();
            string id = new string(identity.SelectMany(b => new[]{(char)('a'+(b >> 4)),(char)('a'+(b & 15))}).ToArray());
            string pin = Convert.ToBase64String(Hash(storeKey));

            // Only the verifier runs here. This payload never executes or gets extracted.
            var signed = Field(1, identity);
            var zip = Join(Bytes(80,75,3,4),new byte[75]);
            var hash = Hash(Join(Encoding.ASCII.GetBytes("CRX3 SignedData\0"),BitConverter.GetBytes(signed.Length),signed,zip));
            var signature = developer.SignHash(hash,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
            var ec = publisher.SignHash(hash);
            var der = Der(48,Join(Unsigned(ec.Take(32).ToArray()),Unsigned(ec.Skip(32).ToArray())));
            var first = Field(2,Join(Field(1,devKey),Field(2,signature)));
            var second = Field(3,Join(Field(1,storeKey),Field(2,der)));
            var meta = Field(10000,signed);
            var header = Join(first,second,meta);
            var file = FileBytes(header,zip);

            // Use the ephemeral publisher only inside this test. No production pin override.
            var authenticate = typeof(StorePackage).GetMethod("Authenticate",BindingFlags.NonPublic|BindingFlags.Static);
            using (var input = new MemoryStream(file))
            {
                var key = authenticate.Invoke(null,new object[]{input,id,pin});
                Check((string)key == Convert.ToBase64String(devKey) && input.Position == 12+header.Length);
            }
            Action<byte[]> invalid = data => {
                try
                {
                    authenticate.Invoke(null,new object[]{new MemoryStream(data),id,pin});
                    throw new Exception("Accepted a modified package.");
                }
                catch (TargetInvocationException e) { Check(e.InnerException is InvalidDataException); }
            };
            invalid(FileBytes(Join(first,meta),zip));
            invalid(FileBytes(Join(second,meta),zip));
            invalid(FileBytes(Join(header,meta),zip));
            invalid(FileBytes(Join(header,Bytes(18,255,255,255,255,255)),zip));
            invalid(FileBytes(Join(header,Field(3,Join(Field(1,storeKey),Field(2,Bytes(48,128))))),zip));
            foreach (int index in new[]{11+first.Length,11+first.Length+second.Length,11+header.Length,file.Length-1})
            {
                var changed = (byte[])file.Clone();
                changed[index] ^= 1;
                invalid(changed);
            }

            Reject(dir,file,id); // Valid signatures from an untrusted publisher.
            Reject(dir,file,new string('a',32));
            Reject(dir,Bytes(1,2),id);
            Reject(dir,Join(file.Take(8).ToArray(),Bytes(255,255,255,127)),id);
            Reject(dir,FileBytes(Bytes(18,128),zip),id);
            Reject(dir,FileBytes(Join(header,meta),zip),id);
            Reject(dir,file.Take(file.Length-1).ToArray(),id);
            file[4] = 2;
            Reject(dir,file,id);
        }
    }

    static void Main()
    {
        var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"WebX-Store-"+Guid.NewGuid().ToString("N")));
        try { Fixture(dir.FullName); }
        finally { dir.Delete(); }
        Console.WriteLine("Passed " + checks + " store package checks.");
    }
}
