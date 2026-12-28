// Runs .github/build-page.mjs with a pretended GitHub API. Nothing leaves this computer.
//   node tests/page-test.mjs
import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { access, mkdtemp, readFile, rm } from 'node:fs/promises';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { after, before, test } from 'node:test';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('..', import.meta.url));
const pages = ['index.html', 'en/index.html', 'impressum.html', 'en/imprint.html'];
const files = ['Blimko-win-Setup.exe', 'Blimko.AppImage', 'Blimko-osx-Setup.pkg'];
let folder, answer;
const server = createServer((request, response) => {
  assert.equal(request.url, '/repos/Dirnei/blimko/releases/latest');
  response.writeHead(answer.status, { 'Content-Type': 'application/json' }).end(JSON.stringify(answer.body ?? {}));
});
before(async () => {
  folder = await mkdtemp(join(tmpdir(), 'blimko-page-'));
  await new Promise(done => server.listen(0, '127.0.0.1', done));
});
after(async () => { server.close(); await rm(folder, { recursive: true }); });

const release = (tag, names) => ({ status: 200, body: { tag_name: tag, assets: names.map(name => ({ name })) } });
let count = 0;
async function build(github, contact = {}) {
  answer = github;
  const target = join(folder, `${++count}`);
  const env = {
    ...process.env, GITHUB_API_URL: `http://127.0.0.1:${server.address().port}`, GITHUB_REPOSITORY: 'Dirnei/blimko', GITHUB_TOKEN: '',
    IMPRESSUM_NAME: 'Test <Person>', IMPRESSUM_ADDRESS: 'Street 1\nTown', IMPRESSUM_EMAIL: 'test@example.invalid', ...contact,
  };
  const error = await new Promise(done => execFile(process.execPath, ['.github/build-page.mjs', target], { cwd: root, env }, (e, _, text) => done(e && text)));
  return { target, error, read: file => readFile(join(target, file), 'utf8') };
}

test('With a release, both pages have the version and all downloads', async () => {
  const { error, read } = await build(release('v1.3.0', files));
  assert.equal(error, null);
  for (const page of pages.slice(0, 2)) {
    const text = await read(page);
    assert.match(text, /Version 1\.3\.0/);
    for (const file of files) assert.ok(text.includes(`href="https://github.com/Dirnei/blimko/releases/latest/download/${file}"`), file);
    assert.doesNotMatch(text, /available soon|bald verfügbar/);
  }
});

test('Without a release, both pages say so and have no download', async () => {
  const { error, read } = await build({ status: 404 });
  assert.equal(error, null);
  assert.match(await read('index.html'), /bald verfügbar/);
  assert.match(await read('en/index.html'), /available soon/);
  for (const page of pages.slice(0, 2)) assert.doesNotMatch(await read(page), /releases\/latest\/download/);
});

test('All contact details are filled in and cannot be markup', async () => {
  const { read } = await build({ status: 404 });
  for (const page of pages) assert.doesNotMatch(await read(page), /\{\{/);
  for (const page of pages.slice(2)) assert.match(await read(page), /Test &#60;Person&#62;\nStreet 1\nTown/);
});

test('Links between the files of the page work', async () => {
  const { target, read } = await build({ status: 404 });
  for (const page of pages)
    for (const [, link] of (await read(page)).matchAll(/(?:href|src)="(?!https:|mailto:|data:)([^"#]+)/g))
      await access(join(target, dirname(page), link));
  for (const [, picture] of (await read('demo.js')).matchAll(/\$\{files\}(\w+)-/g))
    for (const mood of ['ready', 'touch', 'missing']) await access(join(target, `${picture}-${mood}.svg`));
});

for (const [name, github, contact, expected] of [
  ['GitHub fails', { status: 500 }, {}, /GitHub answered with 500/],
  ['A file is missing in the release', release('v1.3.0', files.slice(1)), {}, /has no Blimko-win-Setup\.exe/],
  ['The tag is strange', release('v1"><script>', files), {}, /Unexpected tag/],
  ['The address is missing', { status: 404 }, { IMPRESSUM_ADDRESS: ' ' }, /IMPRESSUM_ADDRESS is missing/],
]) test(`${name}: nothing is built`, async () => {
  const { target, error } = await build(github, contact);
  assert.match(error, expected);
  await assert.rejects(access(target));
});
