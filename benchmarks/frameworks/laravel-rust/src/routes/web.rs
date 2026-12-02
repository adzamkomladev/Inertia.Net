use laravel::prelude::*;

use crate::http::handlers::bench;

pub fn routes(route: &mut Router) {
    route.get("/", bench::home);
    route.get("/todos", bench::todos);
    route.get("/dashboard", bench::dashboard);
    route.get("/todos/new", bench::new_todo);
    route.post("/todos", bench::store);
    route.get("/compute", bench::compute);
    route.get("/compute/parallel", bench::compute_parallel);
}
