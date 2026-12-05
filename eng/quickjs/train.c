// The PGO trainer and native smoke test: renders pages with a bundle through the bridge and compares each output with its golden file.
//   train <bundle.js> <function> <renders per page> <page.json> <golden> [<page.json> <golden> ...]
// <function> is renderInertiaPageRaw for the test fixtures (head lines, <!--inertia-body-->, body: the golden format). Exit code 0
// when every output matched, 1 otherwise.
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

typedef struct qb_runtime qb_runtime;
typedef struct qb_context qb_context;
qb_runtime *qb_runtime_new(size_t memory_limit, size_t max_stack);
void qb_runtime_free(qb_runtime *r);
const char *qb_error(qb_runtime *r);
uint8_t *qb_compile(qb_runtime *r, const char *src, size_t len, size_t *out_len);
void qb_free(void *p);
qb_context *qb_context_new(qb_runtime *r, const uint8_t *bytecode, size_t len, const char *function);
void qb_context_free(qb_context *c);
const char *qb_render(qb_context *c, const char *json, size_t len, size_t *out_len, int *failure);
void qb_release(qb_context *c, const char *p);

// The whole file, NUL-terminated; exits on failure.
static char *slurp(const char *path, size_t *len) {
    FILE *f = fopen(path, "rb");
    if (!f) { fprintf(stderr, "train: cannot open %s\n", path); exit(1); }
    fseek(f, 0, SEEK_END);
    long n = ftell(f);
    fseek(f, 0, SEEK_SET);
    char *buf = malloc((size_t)n + 1);
    if (!buf || fread(buf, 1, (size_t)n, f) != (size_t)n) { fprintf(stderr, "train: cannot read %s\n", path); exit(1); }
    fclose(f);
    buf[n] = 0;
    *len = (size_t)n;
    return buf;
}

int main(int argc, char **argv) {
    if (argc < 6 || (argc - 4) % 2 != 0) {
        fprintf(stderr, "usage: train <bundle.js> <function> <renders per page> <page.json> <golden> [<page.json> <golden> ...]\n");
        return 2;
    }
    int renders = atoi(argv[3]);
    size_t len, code_len = 0;
    char *src = slurp(argv[1], &len);
    qb_runtime *r = qb_runtime_new(256u << 20, 8u << 20);
    uint8_t *code = qb_compile(r, src, len, &code_len);
    if (!code) { fprintf(stderr, "train: %s\n", qb_error(r)); return 1; }
    qb_context *c = qb_context_new(r, code, code_len, argv[2]);
    if (!c) { fprintf(stderr, "train: %s\n", qb_error(r)); return 1; }
    int failed = 0;
    for (int i = 4; i + 1 < argc; i += 2) {
        size_t page_len, golden_len, out_len;
        char *page = slurp(argv[i], &page_len);
        char *golden = slurp(argv[i + 1], &golden_len);
        for (int n = 0; n < renders; n++) {
            int failure;
            const char *out = qb_render(c, page, page_len, &out_len, &failure);
            if (!out) { fprintf(stderr, "train: %s: failure %d: %s\n", argv[i], failure, qb_error(r)); return 1; }
            // The golden files may end with a newline the renderer does not write.
            size_t expected = golden_len;
            while (expected > 0 && (golden[expected - 1] == '\n' || golden[expected - 1] == '\r')) expected--;
            if (out_len != expected || memcmp(out, golden, expected) != 0) {
                size_t at = 0;
                while (at < out_len && at < expected && out[at] == golden[at]) at++;
                fprintf(stderr, "train: render %d of %s differs from %s at byte %zu (lengths %zu and %zu)\n", n + 1, argv[i], argv[i + 1], at,
                    out_len, expected);
                failed = 1;
                n = renders; // one report per page
            }
            qb_release(c, out);
        }
        printf("%s: %d renders%s\n", argv[i], renders, failed ? "" : ", output matches");
        free(page);
        free(golden);
    }
    qb_context_free(c);
    qb_free(code);
    qb_runtime_free(r);
    free(src);
    return failed;
}
