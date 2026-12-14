# 1.13.8 byte-equality checks

`props-probe-check.txt` (`--props-probe check`) and `hot-check.txt` (`--hot-check`) were produced by `tests/Inertia.Net.Benchmarks`
(Release, net10.0, Windows x64) on the release branch. Both are identical, line for line, to the same commands run on v1.13.7
(`0e7221a`): the request-path and props changes leave every response's status, headers and body unchanged.

The timing and allocation figures in the changelog come from the research pass for this release; they were not re-measured here.

## Redis key prefixes (B4)

B4 was gated on a Redis Cluster run. `tests/Inertia.Net.Redis.Tests`, both cluster tests included, passes on net10.0 and net11.0
against Redis 8.2 and a three-node Redis 8.2 cluster (`REDIS_URL`, `REDIS_CLUSTER_URL`). A new test checks that stored key names are
unchanged with a non-ASCII prefix and key.
