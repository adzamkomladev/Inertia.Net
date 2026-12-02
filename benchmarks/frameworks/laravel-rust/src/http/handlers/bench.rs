//! The benchmark app on Laravel for Rust (benchmarks/frameworks/README.md): the same routes, data and React pages as the other apps.
use laravel::inertia::{self, Page, props};
use laravel::prelude::*;
use laravel::{cache, db};
use serde::{Deserialize, Serialize};

use super::compute;

#[derive(Serialize)]
struct Feature {
    title: &'static str,
    body: &'static str,
}

const FEATURES: [Feature; 3] = [
    Feature { title: "Lists", body: "Group todos by project, tag and due date." },
    Feature { title: "Reports", body: "See what got done this week and what slipped." },
    Feature { title: "Teams", body: "Share lists and assign todos to people." },
];

#[derive(Serialize, db::FromRow)]
struct Todo {
    id: i32,
    title: String,
    done: bool,
    priority: i32,
    assignee: String,
    due: String,
}

#[derive(Serialize, Deserialize, db::FromRow)]
struct AssigneeStats {
    assignee: String,
    total: i32,
    done: i32,
    #[serde(rename = "prioritySum")]
    priority_sum: i32,
}

#[derive(Serialize, Deserialize)]
struct Stats {
    total: i32,
    done: i32,
    #[serde(rename = "byAssignee")]
    by_assignee: Vec<AssigneeStats>,
}

pub async fn home() -> Page {
    inertia::render("Home", props! { features => FEATURES })
}

#[laravel::query]
pub struct Paging {
    #[serde(rename = "perPage")]
    per_page: Option<String>,
    page: Option<String>,
}

/// The query string's integer, or the fallback when it is missing or not a number, kept within min..=max.
fn int_param(value: &Option<String>, fallback: i64, min: i64, max: i64) -> i64 {
    value.as_deref().and_then(|text| text.parse::<i64>().ok()).map_or(fallback, |number| number.clamp(min, max))
}

pub async fn todos(Query(paging): Query<Paging>) -> laravel::Result<Page> {
    let per_page = int_param(&paging.per_page, 25, 1, 100);
    let page = int_param(&paging.page, 1, 1, 400);
    let offset = (page - 1) * per_page;
    let todos = db::query!(
        "SELECT id, title, done, priority, assignee, to_char(due_at, 'YYYY-MM-DD') AS due
         FROM todos ORDER BY created_at DESC, id DESC LIMIT {per_page} OFFSET {offset}"
    )
    .select_as::<Todo>()
    .await?;
    Ok(inertia::render("Todos", props! { todos, page, perPage => per_page }))
}

pub async fn dashboard() -> laravel::Result<Page> {
    let stats = cache::remember("bench:dashboard", 60.seconds(), async || {
        let by_assignee = db::query!(
            "SELECT assignee, count(*)::int AS total, (count(*) FILTER (WHERE done))::int AS done, sum(priority)::int AS priority_sum
             FROM todos GROUP BY assignee ORDER BY assignee"
        )
        .select_as::<AssigneeStats>()
        .await?;
        Ok(Stats {
            total: by_assignee.iter().map(|row| row.total).sum(),
            done: by_assignee.iter().map(|row| row.done).sum(),
            by_assignee,
        })
    })
    .await?;
    Ok(inertia::render("Dashboard", props! { stats }))
}

pub async fn new_todo() -> Page {
    inertia::render("Todos/New", ())
}


/// The rules of shared/ts/rules.ts. TrimStrings (a default web middleware) trims the title before the rules run.
#[laravel::input]
#[validate(anyone)]
pub struct NewTodo {
    #[validate(bail, required.message("Enter a title between 3 and 120 characters."), min_length(3).message("Enter a title between 3 and 120 characters."), max_length(120).message("Enter a title between 3 and 120 characters."))]
    title: String,
    #[validate(bail, invalid = "Choose a priority from 0 to 4.", required.message("Choose a priority from 0 to 4."), min_value(0).message("Choose a priority from 0 to 4."), max_value(4).message("Choose a priority from 0 to 4."))]
    priority: i32,
    #[validate(bail, required.message("Choose someone from the team."), one_of("ada", "barbara", "dennis", "grace", "linus").message("Choose someone from the team."))]
    assignee: String,
    #[validate(bail, required.message("Enter a due date in 2026."), regex(r"\A2026-").message("Enter a due date in 2026."), date_format("%Y-%m-%d").message("Enter a due date in 2026."))]
    due: String,
}

pub async fn store(Valid(input): Valid<NewTodo>) -> laravel::Result<Redirect> {
    let NewTodo { title, priority, assignee, due } = input;
    db::query!("INSERT INTO submissions (title, priority, assignee, due_at) VALUES ({title}, {priority}, {assignee}, {due}::date)")
        .insert()
        .await?;
    Ok(Redirect::to("/todos/new"))
}

#[laravel::query]
pub struct Size {
    n: Option<String>,
}

fn size(size: &Size) -> usize {
    int_param(&size.n, 20_000, 16, 1_000_000) as usize
}

pub async fn compute(Query(query): Query<Size>) -> Page {
    let n = size(&query);
    inertia::render("Compute", props! { n, checksum => compute::checksum(n, false).await, parallel => false })
}

pub async fn compute_parallel(Query(query): Query<Size>) -> Page {
    let n = size(&query);
    inertia::render("Compute", props! { n, checksum => compute::checksum(n, true).await, parallel => true })
}
