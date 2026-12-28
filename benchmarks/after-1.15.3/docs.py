"""Measure browser JS for a first docs visit using the Vite manifest. Requires a built docs site."""
import gzip
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

DOCS = Path(__file__).resolve().parents[2] / 'docs/Inertia.Net.Docs'
SHOW = 'ClientApp/pages/Docs/Show.tsx'


def split_articles(target):
    # Client-only sizing experiment. The synchronous QuickJS renderer still needs eager modules.
    for directory in ['ClientApp', 'content']:
        shutil.copytree(DOCS / directory, target / directory)
    for name in ['vite.config.ts', 'package.json', 'tsconfig.json']:
        shutil.copy(DOCS / name, target)
    (target / 'node_modules').symlink_to(DOCS / 'node_modules', target_is_directory=True)
    file = target / 'ClientApp/lib/page-content.ts'
    text = file.read_text()
    old = "const modules = import.meta.glob<DocModule>('/content/docs/**/*.mdx', { eager: true })"
    if old not in text:
        raise ValueError('Expected the eager docs glob')
    file.write_text("import { lazy } from 'react'\n" + text.replace(old, """const loaders = import.meta.glob<DocModule>('/content/docs/**/*.mdx')
const modules = Object.fromEntries(Object.entries(loaders).map(([name, load]) => [name, { default: lazy(load) }]))"""))
    file = target / SHOW
    text = file.read_text().replace('import type { ReactNode }', 'import { Suspense, type ReactNode }')
    component = '<Content components={mdxComponents} />'
    file.write_text(text.replace(component, '<Suspense fallback={null}>' + component + '</Suspense>'))
    subprocess.run(['bun', 'node_modules/vite/bin/vite.js', 'build'], check=True, cwd=target, stdout=sys.stderr)


def report(root, split):
    build = root / 'wwwroot/build'
    manifest = json.loads((build / '.vite/manifest.json').read_text())
    articles = sorted(key for key in manifest if key.endswith('.mdx') and key.startswith('content/docs/'))
    if split and len(articles) != len(list((root / 'content/docs').rglob('*.mdx'))):
        raise ValueError('Expected one dynamic entry for each article')
    sizes = {}
    for page in ['introduction', 'installation', 'pwa', 'all']:
        pending = ['ClientApp/app.tsx', SHOW]
        if split:
            pending.extend(articles if page == 'all' else [f'content/docs/{page}.mdx'])
        files = set()
        while pending:
            item = manifest[pending.pop()]
            name = item['file']
            if name in files:
                continue
            files.add(name)
            pending.extend(item.get('imports', []))
            if name not in sizes:
                data = (build / name).read_bytes()
                sizes[name] = len(data), len(gzip.compress(data, compresslevel=6))
        print('split' if split else 'eager', page, len(files),
              sum(sizes[f][0] for f in files), sum(sizes[f][1] for f in files), sep=',')


print('mode,articles,js_files,bytes,gzip_bytes')
report(DOCS, False)
with tempfile.TemporaryDirectory() as directory:
    split_articles(Path(directory))
    report(Path(directory), True)
