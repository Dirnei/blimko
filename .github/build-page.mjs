// Copies the project page, fills in version and downloads of the latest release and the contact details.
//   node .github/build-page.mjs <target folder>
import { cp, readFile, writeFile } from 'node:fs/promises';

const { GITHUB_API_URL: api, GITHUB_REPOSITORY: repository, GITHUB_TOKEN: token } = process.env;
const target = process.argv[2];

// Not in the repository, so that the address does not stay in the Git history for good.
const contact = {};
for (const key of ['NAME', 'ADDRESS', 'EMAIL']) {
  const value = process.env[`IMPRESSUM_${key}`]?.trim();
  if (!value) throw new Error(`IMPRESSUM_${key} is missing. The page does not go online without contact details.`);
  contact[key] = value.replace(/[&<>"]/g, c => `&#${c.charCodeAt(0)};`);
}

// 404 means that there is none. After other errors the old page stays online.
async function ask(path) {
  const response = await fetch(`${api}/repos/${repository}/${path}`, {
    headers: { Accept: 'application/vnd.github+json', ...(token && { Authorization: `Bearer ${token}` }) },
  });
  if (!response.ok && response.status !== 404) throw new Error(`GitHub answered with ${response.status}`);
  return response.ok ? response.json() : null;
}

// GitHub does not count test versions as the latest release.
const latest = await ask('releases/latest');
let release;
if (latest) {
  const { tag_name: tag, assets } = latest;
  if (!/^v[\d.]+$/.test(tag)) throw new Error(`Unexpected tag: ${tag}`);
  release = { VERSION: tag.slice(1) };
  for (const [key, file] of Object.entries({ WINDOWS: 'Blimko-win-Setup.exe', LINUX: 'Blimko.AppImage', MAC: 'Blimko-osx-Setup.pkg' })) {
    if (!assets.some(asset => asset.name === file)) throw new Error(`${tag} has no ${file}`);
    // This link always leads to the latest version, also if the page was not updated.
    release[key] = `https://github.com/${repository}/releases/latest/download/${file}`;
  }
}

// The newest test version, but only while its stable version is not out.
const isNewer = (a, b) => { const i = a.findIndex((n, i) => n !== b[i]); return i >= 0 && a[i] > b[i]; };
const numbers = version => version.split('-')[0].split('.').map(Number);
const test = (await ask('releases?per_page=100') ?? [])
  .filter(r => r.prerelease && !r.draft && /^v\d+\.\d+\.\d+-[a-z0-9.]+$/.test(r.tag_name))
  .filter(r => !release || isNewer(numbers(r.tag_name.slice(1)), numbers(release.VERSION)))
  .sort((a, b) => b.published_at.localeCompare(a.published_at))[0]?.tag_name;

await cp('site', target, { recursive: true });
for (const name of ['blimko-icon', 'blimko-ready', 'blimko-touch', 'blimko-missing', 'tray-ready', 'tray-touch', 'tray-missing'])
  await cp(`assets/logo/${name}.svg`, `${target}/${name}.svg`);

for (const file of ['index.html', 'en/index.html', 'impressum.html', 'en/imprint.html']) {
  let page = await readFile(`${target}/${file}`, 'utf8');
  if (file.endsWith('index.html')) {
    const parts = /<!--download-->(.*?)<!--release(.*?)\/download-->/s;
    if (!parts.test(page)) throw new Error(`${file}: download marker is missing`);
    page = page.replace(parts, release ? '$2' : '$1');
    const testPart = /<!--test(.*?)\/test-->/s;
    if (!testPart.test(page)) throw new Error(`${file}: test version marker is missing`);
    page = page.replace(testPart, test ? '$1' : '');
  }
  const values = { ...contact, ...release, ...(test && { TEST: test.slice(1), TEST_PAGE: `https://github.com/${repository}/releases/tag/${test}` }) };
  page = page.replace(/\{\{(\w+)\}\}/g, (_, key) => {
    if (!(key in values)) throw new Error(`${file}: ${key} is unknown`);
    return values[key];
  });
  await writeFile(`${target}/${file}`, page);
}
console.log(`Page built with version ${release?.VERSION ?? '(none)'} and test version ${test ?? '(none)'}`);
