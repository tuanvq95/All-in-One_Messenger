import assert from 'node:assert/strict';
import { test } from 'node:test';
import { JSDOM } from 'jsdom';

globalThis.window = new JSDOM('').window;
const { renderMarkdown } = await import('../../Assets/AiChat/render.js');

const page = (markdown) => {
    const body = new JSDOM(`<body>${renderMarkdown(markdown)}</body>`).window.document.body;
    return body;
};
const attributes = (body) => [...body.querySelectorAll('*')].flatMap((e) => [...e.attributes].map((a) => `${a.name}=${a.value}`));

for (const attack of [
    '<script>alert(1)</script>',
    '<img src=x onerror=alert(1)>',
    '<svg><script>alert(1)</script></svg>',
    '<iframe src="https://a.test"></iframe>',
    '<a href="https://a.test" onclick="alert(1)">x</a>',
    '<form action="https://a.test"><input name=x></form>',
    '<style>body{display:none}</style>',
    '<div style="position:fixed;inset:0">x</div>',
]) {
    test(`shown as text: ${attack}`, () => {
        const body = page(`trước ${attack} sau\n\n${attack}`);
        assert.equal(body.querySelector('script,img,svg,iframe,form,input,style,a,div'), null);
        assert.deepEqual(attributes(body), []);
        assert.ok(body.textContent.includes(attack), body.innerHTML);
    });
}

for (const url of ['javascript:alert(1)', 'JaVaScRiPt:alert(1)', 'data:text/html,x', 'file:///c:/x', 'ms-settings:x', '//a.test', 'index.html']) {
    test(`link is not clickable: ${url}`, () => {
        const body = page(`[bấm](${url})`);
        assert.equal(body.querySelector('[href]'), null);
        assert.ok(body.textContent.includes('bấm'));
    });
}

test('a reply that cannot be parsed is shown as it is', () => {
    const body = page(`${'>'.repeat(5000)} <b>sâu</b>\ndòng hai`);
    assert.ok(body.textContent.includes('<b>sâu</b>'));
    assert.equal(body.querySelector('b'), null);
});

test('web links stay and show where they lead', () => {
    const link = page('[bấm](https://a.test/x "tên")').querySelector('a');
    assert.equal(link.getAttribute('href'), 'https://a.test/x');
    assert.equal(link.title, 'https://a.test/x');
    assert.equal(page('xem https://a.test/y').querySelector('a').getAttribute('href'), 'https://a.test/y');
});

test('a remote image becomes a link, it is never loaded', () => {
    const body = page('![sơ đồ](https://a.test/p.png)');
    assert.equal(body.querySelector('img'), null);
    assert.equal(body.querySelector('a').getAttribute('href'), 'https://a.test/p.png');
    assert.ok(body.textContent.includes('sơ đồ'));
});

test('a code block keeps its characters', () => {
    const code = 'if (a < b && c > d) { x = "<b>&amp;</b>"; }';
    for (const language of ['js', 'khong-co', '', '"><script>alert(1)</script>']) {
        const body = page('```' + language + '\n' + code + '\n```');
        assert.equal(body.querySelector('pre code').textContent.trimEnd(), code);
        assert.ok(body.querySelector('button.copy'));
        assert.equal(body.querySelector('script'), null);
    }
});

test('code is highlighted when the language is known', () => {
    assert.ok(page('```python\ndef f(): pass\n```').querySelector('.hljs-keyword'));
});

test('lists, tables, checkboxes and line breaks', () => {
    const body = page('- [x] xong\n- [ ] chưa\n\n| a | b |\n|---|--:|\n| 1 | 2 |\n\ndòng 1\ndòng 2');
    assert.equal(body.querySelectorAll('li').length, 2);
    assert.equal(body.querySelector('input'), null);
    assert.match(body.querySelector('li').textContent, /☑\s*xong/);
    assert.equal(body.querySelector('td').textContent, '1');
    assert.ok(body.querySelector('br'));
});

test('page ids and classes cannot be imitated', () => {
    assert.deepEqual(attributes(page('# tiêu đề\n\n<p id="composer" class="copy">x</p>')), []);
});

test('empty and odd input', () => {
    assert.equal(renderMarkdown(''), '');
    assert.equal(renderMarkdown(null), '');
    assert.ok(renderMarkdown('```\nchưa đóng').includes('chưa đóng'));
});
