let marked = false;
globalThis.renderInertiaPage = async function (json) {
    const page = JSON.parse(json);
    let label = page.props.label;
    switch (page.component) {
        case 'Warm':
            // Replacements reuse the startup page. Only the replacement warmup should time out.
            if (Date.now() - label > 3000) for (;;) {}
            break;
        case 'Loop':
            for (;;) {}
        case 'Pending':
            return new Promise(() => {});
        case 'Reject':
            throw new Error('fixture error');
        case 'Malformed':
            return '{';
        case 'Large':
            return JSON.stringify({ head: [], body: 'x'.repeat(2_000_000) });
        case 'Heap':
            // Keep each ordinary JS array reachable until the isolate hits its heap limit.
            globalThis.fixtureArrays = [];
            for (;;) globalThis.fixtureArrays.push(new Array(65_536).fill(123));
        case 'BackingStore':
            globalThis.fixtureBuffer = new ArrayBuffer(64 * 1024 * 1024);
            break;
        case 'Mark':
            marked = true;
            break;
        case 'Probe':
            if (marked) label = 'stale-' + label;
            break;
        case 'Retained':
            if (!marked) label = 'replaced-' + label;
            break;
        case 'Intl':
            label = new Intl.NumberFormat('en-US').format(12345.5);
            break;
    }
    return JSON.stringify({
        head: ['<title>V8 smoke</title>'],
        body: '<div data-server-rendered="true">' + label + '</div>'
    });
};
