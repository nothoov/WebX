use super::*;

const PAGE: &str = "https://news.example/article";
const RESOURCES: &str = r#"[
    {"name":"demo.js","kind":{"mime":"application/javascript"},"content":"ZnVuY3Rpb24gZGVtbygpIHsgcmV0dXJuIDE7IH0="},
    {"name":"restricted.js","kind":{"mime":"application/javascript"},"permission":1,"content":"ZnVuY3Rpb24gdHJ1c3RlZERlbW8oKSB7IHJldHVybiAyOyB9"},
    {"name":"empty.js","kind":{"mime":"application/javascript"},"content":"LyogZW1wdHkgKi8="}
]"#;

#[test]
fn request_context_and_exceptions() {
    let (engine, stats) = compile(
        "||cdn.example^$script,third-party,domain=news.example\n\
         @@||cdn.example/article.js$script\n\
         ||ads.example^$xhr,method=post\n\
         @@||excluded.example^\n\
         /banner[0-9]+[.]gif/$image\n\
         news.example##.promotion",
        "[]",
        "",
    )
    .unwrap();
    assert_eq!(stats["network"], 5);
    assert_eq!(stats["cosmetic"], 1);
    let script = "https://cdn.example/other.js";
    assert_eq!(
        check(&engine, script, PAGE, "script", "GET").unwrap()["block"],
        true
    );
    assert!(check(&engine, script, PAGE, "media", "GET").is_none());
    assert!(check(&engine, script, script, "script", "GET").is_none());
    assert_eq!(
        check(
            &engine,
            "https://cdn.example/article.js",
            PAGE,
            "script",
            "GET"
        )
        .unwrap()["block"],
        false
    );
    assert_eq!(
        check(&engine, "https://excluded.example/", PAGE, "script", "GET").unwrap()["exception"],
        true
    );
    let xhr = "https://ads.example/api";
    assert!(check(&engine, xhr, PAGE, "xhr", "GET").is_none());
    assert_eq!(
        check(&engine, xhr, PAGE, "xhr", "POST").unwrap()["block"],
        true
    );
    assert_eq!(
        check(
            &engine,
            "https://cdn.example/banner17.gif",
            PAGE,
            "image",
            "GET"
        )
        .unwrap()["block"],
        true
    );
}

#[test]
fn redirect_rewrite_and_csp() {
    let (engine, _) = compile(
        "||ads.example^$script,redirect=empty.js\n\
         ||static.example^$script,redirect-rule=empty.js\n\
         ||news.example^$removeparam=ref\n\
         ||news.example^$csp=object-src 'none'",
        RESOURCES,
        "",
    )
    .unwrap();
    let block = check(
        &engine,
        "https://ads.example/show.js",
        PAGE,
        "script",
        "GET",
    )
    .unwrap();
    assert_eq!(block["block"], true);
    assert_eq!(
        block["redirect"],
        "data:application/javascript;base64,LyogZW1wdHkgKi8="
    );
    assert!(
        check(
            &engine,
            "https://static.example/show.js",
            PAGE,
            "script",
            "GET"
        )
        .is_none()
    );
    let page = check(
        &engine,
        "https://news.example/article?ref=x&id=123",
        PAGE,
        "document",
        "GET",
    )
    .unwrap();
    assert_eq!(page["block"], false);
    assert_eq!(page["csp"], "object-src 'none'");
    assert_eq!(page["rewrite"], "https://news.example/article?id=123");
}

#[test]
fn cosmetic_and_generic_rules() {
    let (engine, _) = compile(
        "news.example##.promotion\n\
         news.example##aside:has-text(Sponsored)\n\
         ##.banner\n\
         ###ad-slot\n\
         news.example#@#.banner\n\
         @@||static.example^$generichide",
        "[]",
        "",
    )
    .unwrap();
    let site = page(&engine, PAGE);
    assert_eq!(site["hide"], json!([".promotion"]));
    assert!(
        site["procedural"][0]
            .as_str()
            .unwrap()
            .contains("Sponsored")
    );
    assert_eq!(site["exceptions"], json!([".banner"]));
    assert_eq!(
        page(&engine, "https://static.example/")["generichide"],
        true
    );
    let selectors = generic(
        &engine,
        r#"["banner"]"#,
        r#"["ad-slot"]"#,
        &site["exceptions"].to_string(),
    );
    assert_eq!(selectors, Some(json!(["#ad-slot"])));
    assert!(generic(&engine, "bad json", "[]", "[]").is_none());
}

#[test]
fn scriptlet_permissions() {
    let (engine, stats) = compile(
        "news.example##+js(demo)\nnews.example##+js(restricted)",
        RESOURCES,
        "trusted.example##+js(restricted)",
    )
    .unwrap();
    assert_eq!(stats["resources"], 3);
    let untrusted = page(&engine, PAGE);
    let script = untrusted["script"].as_str().unwrap();
    assert!(script.contains("function demo("));
    assert!(!script.contains("trustedDemo"));
    assert!(
        page(&engine, "https://trusted.example/")["script"]
            .as_str()
            .unwrap()
            .contains("trustedDemo")
    );
    assert!(compile("||ads.example^", "invalid", "").is_err());
    assert!(compile("! comments only", "[]", "").is_err());
}

fn take(value: Output) -> Value {
    assert!(!value.is_null());
    unsafe {
        let result = serde_json::from_slice(CStr::from_ptr(value).to_bytes()).unwrap();
        wx_free(value);
        result
    }
}

#[test]
fn ffi_load_rollback_and_concurrent_readers() {
    unsafe {
        let loaded = take(wx_load(
            c"||ads.example^\n##.banner".as_ptr(),
            c"[]".as_ptr(),
            c"".as_ptr(),
        ));
        assert_eq!(loaded["ok"], true);
        let failed = take(wx_load(c"!".as_ptr(), c"[]".as_ptr(), c"".as_ptr()));
        assert_eq!(failed["ok"], false);
        assert_eq!(
            take(wx_generic(
                c"[\"banner\"]".as_ptr(),
                c"[]".as_ptr(),
                c"[]".as_ptr()
            )),
            json!([".banner"])
        );
        assert_eq!(
            take(wx_page(c"https://news.example/".as_ptr()))["generichide"],
            false
        );
        assert!(wx_page(ptr::null()).is_null());
        assert!(wx_page(c"\xff".as_ptr()).is_null());
        wx_free(ptr::null_mut());
        std::thread::scope(|scope| {
            for _ in 0..4 {
                scope.spawn(|| {
                    for _ in 0..50 {
                        let decision = take(wx_check(
                            c"https://ads.example/api".as_ptr(),
                            c"https://news.example/".as_ptr(),
                            c"xhr".as_ptr(),
                            c"GET".as_ptr(),
                        ));
                        assert_eq!(decision["block"], true);
                    }
                });
            }
        });
    }
}
