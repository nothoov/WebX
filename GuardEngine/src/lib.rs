//! WebX Guard. Native host bindings for adblock-rust.
//!
//! The Windows host passes UTF-8 strings terminated with a single zero byte.
//! We borrow input only for the duration of a call. The caller owns every
//! non-null JSON result and must return it exactly once to wx_free.

use adblock::{
    Engine, FilterSet,
    lists::ParseOptions,
    request::Request,
    resources::{InMemoryResourceStorage, PermissionMask, Resource},
};
use serde_json::{Value, json};
use std::{
    collections::HashSet,
    ffi::{CStr, CString, c_char},
    panic::{UnwindSafe, catch_unwind},
    ptr,
    sync::RwLock,
};

// A single read-only ruleset serves all windows. No page data, request logs,
// cookies, or per-site preferences are shared through this library.
static ENGINE: RwLock<Option<Engine>> = RwLock::new(None);

fn compile(rules: &str, resources: &str, trusted: &str) -> Result<(Engine, Value), &'static str> {
    let mut lists = FilterSet::new(false);
    lists.add_filter_list(rules.to_owned(), ParseOptions::default());
    // Only a separate list vetted and embedded by the application may
    // reference resources requiring permission bit 1.
    if !trusted.is_empty() {
        lists.add_filter_list(
            trusted.to_owned(),
            ParseOptions {
                permissions: PermissionMask::from_bits(1),
                ..ParseOptions::default()
            },
        );
    }
    let mut engine = Engine::new_with_filter_set(lists);
    let info = engine.get_debug_info();
    let network: u32 = info
        .source_info
        .iter()
        .map(|s| s.network_filter_count)
        .sum();
    let cosmetic: u32 = info
        .source_info
        .iter()
        .map(|s| s.cosmetic_filter_count)
        .sum();
    if network + cosmetic == 0 {
        return Err("No valid filtering rules");
    }
    let entries: Vec<Resource> =
        serde_json::from_str(resources).map_err(|_| "Invalid resource list")?;
    let count = entries.len();
    let mut storage = InMemoryResourceStorage::default();
    for resource in entries {
        storage
            .add_resource(resource)
            .map_err(|_| "Invalid or duplicate resource")?;
    }
    engine.use_resource_storage(storage);
    let status = json!({
        "ok": true, "version": "0.13.7", "rules": network + cosmetic,
        "network": network, "cosmetic": cosmetic, "resources": count, "bytes": info.flatbuffer_size
    });
    Ok((engine, status))
}

fn check(engine: &Engine, url: &str, source: &str, kind: &str, method: &str) -> Option<Value> {
    let request = Request::new(url, source, kind, method).ok()?;
    // Check exceptions even without an engine match. The host also has a
    // separate domain blocklist, which can match a more specific exception.
    let decision = engine.check_network_request_subset(&request, false, true);
    let block = decision.should_block();
    let exception = decision.exception.is_some();
    let csp = engine.get_csp_directives(&request);
    if !block && !exception && decision.rewritten_url.is_none() && csp.is_none() {
        return None;
    }
    // A $redirect-rule result without a blocking match does not block.
    let redirect = decision
        .redirect
        .filter(|v| block && v.starts_with("data:"));
    let rewrite = decision.rewritten_url.filter(|_| !block);
    Some(json!({
        "block":block, "exception":exception, "redirect":redirect, "rewrite":rewrite, "csp":csp
    }))
}

fn page(engine: &Engine, url: &str) -> Value {
    let site = engine.url_cosmetic_resources(url);
    json!({
        "hide":site.hide_selectors, "procedural":site.procedural_actions,
        "exceptions":site.exceptions, "script":site.injected_script, "generichide":site.generichide
    })
}

fn generic(engine: &Engine, classes: &str, ids: &str, exceptions: &str) -> Option<Value> {
    let classes: Vec<String> = serde_json::from_str(classes).ok()?;
    let ids: Vec<String> = serde_json::from_str(ids).ok()?;
    let exceptions: HashSet<String> = serde_json::from_str(exceptions).ok()?;
    let selectors = engine.hidden_class_id_selectors(classes, ids, &exceptions);
    (!selectors.is_empty()).then(|| json!(selectors))
}

type Input = *const c_char;
type Output = *mut c_char;

// SAFETY: a non-null pointer must remain readable through the first NUL
// and immutable for the lifetime of the returned borrow.
unsafe fn read<'a>(input: Input, limit: usize) -> Option<&'a str> {
    if input.is_null() {
        return None;
    }
    let value = unsafe { CStr::from_ptr(input) };
    (value.count_bytes() <= limit)
        .then(|| value.to_str().ok())
        .flatten()
}

// Panics in the rules engine must never unwind through the foreign ABI.
// The hot path (an ordinary allowed request) needs no JSON allocation.
fn ffi(f: impl FnOnce() -> Option<Value> + UnwindSafe) -> Output {
    catch_unwind(|| {
        let result = f()?;
        let bytes = serde_json::to_vec(&result).ok()?;
        Some(CString::new(bytes).ok()?.into_raw())
    })
    .ok()
    .flatten()
    .unwrap_or(ptr::null_mut())
}

/// # Safety
/// Inputs must be valid NUL-terminated strings for the duration of the call.
/// The caller must trust the installed rules and executable resources.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn wx_load(rules: Input, resources: Input, trusted: Input) -> Output {
    ffi(|| {
        let rules = unsafe { read(rules, 64 << 20)? };
        let resources = unsafe { read(resources, 32 << 20)? };
        let trusted = unsafe { read(trusted, 8 << 20)? };
        // Compile outside the write lock. A failed update preserves the
        // previous ruleset and readers can continue matching while we work.
        match compile(rules, resources, trusted) {
            Ok((engine, status)) => {
                let previous = ENGINE.write().ok()?.replace(engine);
                drop(previous);
                Some(status)
            }
            Err(error) => Some(json!({"ok":false,"error":error})),
        }
    })
}

/// # Safety
/// Inputs must be valid NUL-terminated strings for the duration of the call.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn wx_check(url: Input, source: Input, kind: Input, method: Input) -> Output {
    ffi(|| {
        let url = unsafe { read(url, 256 << 10)? };
        let source = unsafe { read(source, 256 << 10)? };
        let kind = unsafe { read(kind, 32)? };
        let method = unsafe { read(method, 32)? };
        check(ENGINE.read().ok()?.as_ref()?, url, source, kind, method)
    })
}

/// # Safety
/// Input must be a valid NUL-terminated string for the duration of the call.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn wx_page(url: Input) -> Output {
    ffi(|| {
        let url = unsafe { read(url, 256 << 10)? };
        Some(page(ENGINE.read().ok()?.as_ref()?, url))
    })
}

/// # Safety
/// Inputs must be valid NUL-terminated JSON arrays for the duration of the call.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn wx_generic(classes: Input, ids: Input, exceptions: Input) -> Output {
    ffi(|| {
        let classes = unsafe { read(classes, 1 << 20)? };
        let ids = unsafe { read(ids, 1 << 20)? };
        let exceptions = unsafe { read(exceptions, 1 << 20)? };
        generic(ENGINE.read().ok()?.as_ref()?, classes, ids, exceptions)
    })
}

/// # Safety
/// The pointer must be null or an unmodified result from this library that
/// has not previously been freed.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn wx_free(value: Output) {
    if !value.is_null() {
        drop(unsafe { CString::from_raw(value) });
    }
}

#[cfg(test)]
mod tests;
