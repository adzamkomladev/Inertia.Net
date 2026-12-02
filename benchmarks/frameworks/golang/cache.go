package main

import (
	"context"
	"net/http"
	"net/http/httptest"
	"os"
	"strings"
	"sync"
	"sync/atomic"
	"time"

	"github.com/gin-gonic/gin"
)

// BENCH_TUNED=1: an in-memory response cache with stale-while-revalidate, set like Inertia.Net tuned (pages 60 s, todo lists 10 s).
// Gin has no maintained cache middleware with stale-while-revalidate (gin-contrib/cache is unmaintained and expires hard), so this is
// a small one. The key is the path, query string and X-Inertia headers, so a first visit (HTML) and a visit (JSON) stay apart.
var tuned = os.Getenv("BENCH_TUNED") == "1"

var inertiaHeaders = []string{"X-Inertia", "X-Inertia-Version", "X-Inertia-Partial-Component", "X-Inertia-Partial-Data", "X-Inertia-Partial-Except", "X-Inertia-Reset"}

type cachedResponse struct {
	header     http.Header
	body       []byte
	fetched    time.Time
	refreshing atomic.Bool
}

type responseCache struct {
	mu      sync.RWMutex
	entries map[string]*cachedResponse
}

var cache = &responseCache{entries: map[string]*cachedResponse{}}

// cached wraps a GET route. Entries older than ttl are served stale while one background request refreshes them; entries older than
// 6 x ttl are dropped. Requests that carry flashed validation errors skip the cache, as the Laravel profile does.
func (a *app) cached(h http.Handler, ttl time.Duration) gin.HandlerFunc {
	if !tuned {
		return func(c *gin.Context) { h.ServeHTTP(c.Writer, c.Request) }
	}
	return func(c *gin.Context) {
		r := c.Request
		if a.flash.has(sessionFrom(r.Context())) {
			h.ServeHTTP(c.Writer, r)
			return
		}
		var key strings.Builder
		key.WriteString(r.URL.Path + "?" + r.URL.RawQuery)
		for _, name := range inertiaHeaders {
			key.WriteString("|" + r.Header.Get(name))
		}
		k := key.String()

		cache.mu.RLock()
		e := cache.entries[k]
		cache.mu.RUnlock()
		age := time.Duration(0)
		if e != nil {
			age = time.Since(e.fetched)
		}
		if e == nil || age > 6*ttl {
			if e = fill(k, h, r); e == nil {
				h.ServeHTTP(c.Writer, r) // not cacheable (not a 200): answer it for real
				return
			}
		} else if age > ttl && e.refreshing.CompareAndSwap(false, true) {
			go func() { defer e.refreshing.Store(false); fill(k, h, r) }()
		}
		for name, values := range e.header {
			c.Writer.Header()[name] = values
		}
		c.Writer.Write(e.body)
	}
}

// fill runs the handler into a recorder, detached from the client so a refresh outlives the request that triggered it.
func fill(k string, h http.Handler, r *http.Request) *cachedResponse {
	rec := httptest.NewRecorder()
	h.ServeHTTP(rec, r.Clone(context.WithoutCancel(r.Context())))
	if rec.Code != http.StatusOK {
		return nil
	}
	header := rec.Header().Clone()
	header.Del("Set-Cookie")
	e := &cachedResponse{header: header, body: rec.Body.Bytes(), fetched: time.Now()}
	cache.mu.Lock()
	cache.entries[k] = e
	cache.mu.Unlock()
	return e
}
