# Inertia.Net.Pwa.Redis

Share PWA write and push limits across ASP.NET Core apps and workers with Redis. This optional provider extends the local limits introduced in Inertia.Net.Pwa 1.15.2. Use matching package versions.

## Setup

Register one long-lived StackExchange.Redis multiplexer per app, or reuse the one you already have. Configure the same scope on every web server and delivery worker.

```csharp
using Inertia.Net.Pwa;
using StackExchange.Redis;

var redis = builder.Configuration.GetConnectionString("Redis")
    ?? throw new InvalidOperationException("Set the Redis connection string.");
builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redis));
builder.Services.AddInertiaPwaRedisLimits(scope: "orders-prod");
```

Continue to configure the actual limits in `AddInertiaPwa` and `EnablePushNotifications`. Keep the same values and event IDs on all workers. The daily push allowance, per-device attempts, event fan-out, deadline and per-partition event rate are reserved together. The same store limits sync, enrollment and new installation writes. Local concurrency and queue slots still protect each process.

## Deployment

- Use persistent Redis 6.2 or newer with `noeviction`. Choose [persistence and replication](https://redis.io/docs/latest/operate/oss_and_stack/management/persistence/) to meet your loss tolerance. Eviction, flushes or lost writes on failover can reopen capacity. Use a dedicated store for budgets.
- Allow Lua scripts and the TIME, GET, SET, INCR and PTTL commands. Each application scope uses one Redis Cluster slot. Keys have automatic expiries. Changing the database or scope starts a new allowance.
- Storage errors propagate before a protected write or provider call. An uncertain or cancelled request can still consume an allowance. Keep durable limits on stored devices and pending jobs in the host.

See the [PWA guide](https://inertia-dotnet.temtem.dev/docs/pwa#share-limits-across-workers) for rollout and [default limits](https://github.com/adzamkomladev/Inertia.Net/tree/main/src/Inertia.Net.Pwa#spending-limits).

## Monitor the store

Inject `IPwaBudgetMonitor` to read the daily counter and check the deployment policy. The `Inertia.Net.Pwa` meter reports decisions, duration and Redis retries. Fixed-window writes use one script. A delivery validates event and rate observations and advances the current daily count atomically. Investigate sustained retries before adding workers. See the [usage guide](https://inertia-dotnet.temtem.dev/docs/pwa#monitor-daily-usage).
