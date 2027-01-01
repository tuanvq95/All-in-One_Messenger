// Turns a reply of the AI into HTML. The reply is not trusted: HTML in it is shown as text,
// pictures become links, and DOMPurify checks the result once more.
import highlight from './vendor/highlight.js';
import { Marked } from './vendor/marked.js';
import createPurify from './vendor/purify.js';

const MAX_HIGHLIGHT_LENGTH = 50_000; // longer code is shown in one color, to stay fast

const ALLOWED = {
    ALLOWED_TAGS: [
        'a', 'blockquote', 'br', 'button', 'code', 'del', 'div', 'em', 'h1', 'h2', 'h3', 'h4', 'h5', 'h6', 'hr',
        'li', 'ol', 'p', 'pre', 'span', 'strong', 'table', 'tbody', 'td', 'th', 'thead', 'tr', 'ul',
    ],
    ALLOWED_ATTR: ['align', 'class', 'href', 'start', 'title', 'type'],
    ALLOWED_URI_REGEXP: /^https?:\/\//i,
    ALLOW_DATA_ATTR: false,
    ALLOW_ARIA_ATTR: false,
};

const purify = createPurify(window);

const escape = (text) => String(text)
    .replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');

const link = (href, html) => (/^https?:\/\//i.test(href) ? `<a href="${escape(href)}" title="${escape(href)}">${html}</a>` : html);

const marked = new Marked({
    gfm: true,
    breaks: true,
    renderer: {
        html: ({ text, block }) => (block ? `<p>${escape(text)}</p>` : escape(text)),
        link({ href, tokens }) { return link(href, this.parser.parseInline(tokens)); },
        image: ({ href, text }) => link(href, escape(text || href)),
        checkbox: ({ checked }) => (checked ? '☑ ' : '☐ '),
        code({ text, lang }) {
            const language = (lang ?? '').match(/^\S*/)[0];
            const known = text.length <= MAX_HIGHLIGHT_LENGTH && highlight.getLanguage(language);
            const html = known ? highlight.highlight(text, { language, ignoreIllegals: true }).value : escape(text);
            return '<div class="code"><div class="code-head">'
                + `<span>${escape(language)}</span><button type="button" class="copy">Sao chép</button>`
                + `</div><pre><code>${html}</code></pre></div>`;
        },
    },
});

export function renderMarkdown(text) {
    const source = String(text ?? '');
    let html;
    try {
        html = marked.parse(source);
    } catch { // e.g. thousands of nested quotes
        html = `<p>${escape(source).replaceAll('\n', '<br>')}</p>`;
    }
    return purify.sanitize(html, ALLOWED);
}
