use std::process::ExitCode;

// The scaffold's allocator, as a new Laravel for Rust application ships it.
#[global_allocator]
static GLOBAL: mimalloc::MiMalloc = mimalloc::MiMalloc;

fn main() -> ExitCode {
    app::configure().run()
}
