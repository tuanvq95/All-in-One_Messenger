import assert from 'node:assert/strict';
import { test } from 'node:test';
import { modesFor, suggest } from '../../Assets/AiChat/commands.js';

const samples = [{ name: '/review', description: 'Đọc lại thay đổi' }, { name: '/Dich', description: '' }];
const names = (text) => suggest(text, samples).map((s) => s.name);

test('a slash shows the system commands and the samples', () => {
    const all = names('/');
    for (const name of ['/help', '/stop', '/resume', '/model', '/mode', '/ok', '/no', '/delete', '/review', '/Dich']) assert.ok(all.includes(name), name);
    for (const name of ['/open', '/new']) assert.ok(!all.includes(name), name);
    assert.ok(suggest('/', samples).every((s) => typeof s.description === 'string'));
});

test('what follows the slash filters the list', () => {
    assert.deepEqual(names('/re'), ['/resume', '/review']);
    assert.deepEqual(names('/di'), ['/Dich']);
    assert.deepEqual(names('/khong-co'), []);
});

test('the list closes after the name, and never opens inside ordinary text', () => {
    for (const text of ['/re ', '/review sửa giúp', '/model\n', 'và/hoặc', 'xem src/app.js', '', ' /re', 'a\n/re']) assert.deepEqual(names(text), [], text);
});

test('modes of each provider, without the ones the AI server never allows', () => {
    assert.deepEqual(modesFor('claude'), ['plan', 'dontAsk', 'default', 'acceptEdits']);
    assert.deepEqual(modesFor('codex'), ['read-only', 'workspace-write']);
    assert.deepEqual(modesFor('other'), []);
});
