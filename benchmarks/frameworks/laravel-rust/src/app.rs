use laravel::foundation::ApplicationBuilder;
use laravel::{Application, inertia};

use crate::http::middleware::{HandleInertiaRequests, ResponseCache};
use crate::routes;

pub fn configure() -> ApplicationBuilder {
    Application::configure()
        .with_routing(|routing, _| {
            routing.web(routes::web::routes).health("/up");
        })
        .with_middleware(|middleware, _| {
            // Production only answers APP_URL's host; the benchmark reaches the container as 127.0.0.1.
            middleware.trust_hosts(["127.0.0.1", "localhost"]);
            middleware.web(|web| {
                // BENCH_TUNED=1: cache whole responses (see ResponseCache). It must come before Inertia's middleware.
                if std::env::var("BENCH_TUNED").is_ok_and(|v| v == "1") {
                    web.append(ResponseCache);
                }
                web.append(inertia::middleware(HandleInertiaRequests));
            });
        })
}

pub fn create() -> Application {
    configure().create()
}
