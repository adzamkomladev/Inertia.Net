use laravel::inertia;

// Shares nothing: the pages' props must be exactly the ones every other app sends.
pub struct HandleInertiaRequests;

impl inertia::Middleware for HandleInertiaRequests {}
