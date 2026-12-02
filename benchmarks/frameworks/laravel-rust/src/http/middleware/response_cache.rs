use std::sync::{Arc, Mutex};

use laravel::axum::body::{Body, to_bytes};
use laravel::cache;
use laravel::http::{HeaderValue, Method, Middleware, Next, Request, Response, StatusCode, header};
use laravel::session::Session;
use laravel::time::ToSpan;
use serde::{Deserialize, Serialize};

/// The tuned app's whole-response cache (BENCH_TUNED=1): the benchmark README's "pages 60 s, todo lists 10 s, served stale while they
/// refresh, in the app's memory". Laravel for Rust ships no response-cache middleware, so this is a middleware over its own
/// `cache::flexible` (stale while refreshing) on the `memory` store. It sits after PreventRequestForgery and before Inertia's middleware,
/// so it caches the finished page, and the session and XSRF cookies, set by the middleware around it, never enter the cache.
pub struct ResponseCache;

#[derive(Serialize, Deserialize)]
struct Stored {
    status: u16,
    headers: Vec<(String, String)>,
    body: String,
}

/// Session keys that make a page differ from the shared one: validation errors, flash data, old input.
const PERSONAL: [&str; 5] = ["errors", "inertia.errors", "inertia.flash_data", "_old_input", "_flash.new"];

impl Middleware for ResponseCache {
    async fn handle(&self, request: Request, next: Next) -> laravel::Result<Response> {
        let ttl = match request.path() {
            "/" | "/dashboard" | "/todos/new" => 60,
            "/todos" => 10,
            _ => return Ok(next.run(request).await), // compute and everything else
        };
        if request.method() != Method::GET || request.extension::<Session>().is_some_and(|s| PERSONAL.iter().any(|key| s.has(key))) {
            return Ok(next.run(request).await);
        }

        // HTML (first visit) and JSON (X-Inertia) share a URL, so the visit kind is part of the key.
        let visit = if request.header("x-inertia").is_some() { "inertia" } else { "html" };
        let key = format!("resp:{visit}:{}", request.uri().path_and_query().map_or("/", |p| p.as_str()));

        // A response that must not be cached (an error, a redirect) is parked here and the callback fails, so nothing is stored.
        let parked: Arc<Mutex<Option<Response>>> = Arc::default();
        let park = Arc::clone(&parked);
        let stored = cache::store("memory")?
            .flexible(&key, ttl.seconds(), 5.minutes(), move || async move {
                let response = next.run(request).await;
                let (mut parts, body) = response.into_http().into_parts();
                let bytes = to_bytes(body, 8 << 20).await?;
                let body = String::from_utf8(bytes.to_vec());
                match body {
                    Ok(body) if parts.status == StatusCode::OK && !parts.headers.contains_key(header::SET_COOKIE) => Ok(Stored {
                        status: 200,
                        headers: parts
                            .headers
                            .iter()
                            .filter(|(name, _)| *name != header::CONTENT_LENGTH)
                            .filter_map(|(name, value)| Some((name.to_string(), value.to_str().ok()?.to_owned())))
                            .collect(),
                        body,
                    }),
                    _ => {
                        parts.headers.remove(header::CONTENT_LENGTH);
                        *park.lock().unwrap() = Some(Response::from_http(laravel::axum::http::Response::from_parts(parts, Body::from(bytes))));
                        Err(std::io::Error::other("not cacheable").into())
                    }
                }
            })
            .await;

        match stored {
            Ok(stored) => {
                let mut response = laravel::axum::http::Response::new(Body::from(stored.body));
                for (name, value) in stored.headers {
                    if let (Ok(name), Ok(value)) = (header::HeaderName::try_from(name), HeaderValue::try_from(value)) {
                        response.headers_mut().append(name, value);
                    }
                }
                Ok(Response::from_http(response))
            }
            Err(error) => parked.lock().unwrap().take().ok_or(error),
        }
    }
}
