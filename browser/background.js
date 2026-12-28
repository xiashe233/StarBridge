// Everything here talks only to xivmodarchive.com and to StarBridge on this computer.
const PACK = /\.(pmp|ttmp2|zip|rar|7z)$/i;
const SITE = /^https:\/\/(?:www\.)?xivmodarchive\.com\/modid\/(\d+)/i;
const HOST = /^https:\/\/([\w-]+\.)*xivmodarchive\.com\//i;
const SOON = 10 * 60 * 1000;

// StarBridge writes key.json into this folder. It is read again each time, so a new key needs no reload.
async function call(path, body) {
  const conf = await (await fetch(chrome.runtime.getURL('key.json'), {cache: 'no-store'})).json();
  const answer = await fetch(`http://127.0.0.1:${conf.port}${path}`, {
    method: body ? 'POST' : 'GET',
    headers: {'X-Star-Key': conf.key, 'Content-Type': 'application/json'},
    body: body && JSON.stringify(body), signal: AbortSignal.timeout(10000)
  });
  if (!answer.ok) throw new Error('StarBridge ' + answer.status);
  return answer.json();
}

// Service worker events overlap, so changes to stored lists run one after another.
let chain = Promise.resolve();
const inOrder = work => (chain = chain.then(work, work));

async function picture(url) {
  if (!HOST.test(url || '')) return '';
  try {
    const blob = await (await fetch(url, {credentials: 'include', signal: AbortSignal.timeout(15000)})).blob();
    if (!blob.type.startsWith('image/') || blob.size > 30e6) return '';
    const image = await createImageBitmap(blob);
    const scale = Math.min(1, 1280 / Math.max(image.width, image.height));
    const canvas = new OffscreenCanvas(Math.max(1, Math.round(image.width * scale)), Math.max(1, Math.round(image.height * scale)));
    const pen = canvas.getContext('2d');
    pen.fillStyle = '#fff';
    pen.fillRect(0, 0, canvas.width, canvas.height);
    pen.drawImage(image, 0, 0, canvas.width, canvas.height);
    const bytes = new Uint8Array(await (await canvas.convertToBlob({type: 'image/jpeg', quality: 0.88})).arrayBuffer());
    let text = '';
    for (let i = 0; i < bytes.length; i += 8192) text += String.fromCharCode(...bytes.subarray(i, i + 8192));
    return btoa(text);
  } catch { return ''; }
}

// Kept for later when the game is not running.
async function send(path, body) {
  try { await call(path, body); return true; } catch {
    await inOrder(async () => {
      const {outbox = []} = await chrome.storage.local.get('outbox');
      outbox.push({path, body, time: Date.now()});
      await chrome.storage.local.set({outbox: outbox.slice(-12)});
    });
    chrome.alarms.create('outbox', {periodInMinutes: 1});
    return false;
  }
}
const flush = () => inOrder(async () => {
  let {outbox = []} = await chrome.storage.local.get('outbox');
  outbox = outbox.filter(x => Date.now() - x.time < 3 * 24 * 3600e3);
  while (outbox.length) {
    try { await call(outbox[0].path, outbox[0].body); } catch { break; }
    outbox.shift();
  }
  await chrome.storage.local.set({outbox});
  if (!outbox.length) chrome.alarms.clear('outbox');
});
chrome.alarms.onAlarm.addListener(flush);

async function installed() {
  try {
    const {mods} = await call('/installed');
    await chrome.storage.local.set({mods});
    flush();
    return {mods, live: true};
  } catch {
    const {mods = []} = await chrome.storage.local.get('mods');
    return {mods, live: false};
  }
}

const details = page => ({url: page.url, title: page.title, author: page.author, affects: page.affects});

chrome.runtime.onMessage.addListener((message, sender, reply) => {
  if (sender.id !== chrome.runtime.id) return;
  if (message.type === 'installed') { installed().then(reply); return true; }
  if (message.type === 'confirm' && SITE.test(message.page?.url || '')) {
    call('/confirm', {folder: message.folder, ...details(message.page)}).then(() => reply(true), () => reply(false));
    return true;
  }
  if (message.type === 'click' && SITE.test(message.page?.url || ''))
    inOrder(async () => {
      const {clicks = []} = await chrome.storage.session.get('clicks');
      const id = SITE.exec(message.page.url)[1];
      const rest = clicks.filter(x => x.id !== id && Date.now() - x.time < SOON);
      await chrome.storage.session.set({clicks: [...rest, {id, time: Date.now(), page: message.page}].slice(-20)});
    });
});

chrome.downloads.onChanged.addListener(async change => {
  if (change.state?.current !== 'complete') return;
  const [item] = await chrome.downloads.search({id: change.id});
  if (!item || !PACK.test(item.filename)) return;
  await chain;
  const {clicks = []} = await chrome.storage.session.get('clicks');
  const started = Date.parse(item.startTime);
  const near = clicks.filter(x => x.time <= started + 3000 && started - x.time < SOON).sort((a, b) => b.time - a.time);
  const from = SITE.exec(item.referrer || '')?.[1];
  const own = HOST.test(item.url || '') || HOST.test(item.finalUrl || '') || HOST.test(item.referrer || '');
  // The page address is proof. Otherwise one single click just before counts, and anything vaguer is asked in StarBridge.
  const exact = from && clicks.find(x => x.id === from);
  const click = exact || near[0];
  if (!click) return;
  const sure = !!exact || own && near.length === 1;
  send('/download', {file: item.filename, sure, image: await picture(click.page.image), ...details(click.page)});
});

chrome.runtime.onInstalled.addListener(() => chrome.contextMenus.create({
  id: 'cover', title: '设为星匣封面', contexts: ['image'],
  documentUrlPatterns: ['https://www.xivmodarchive.com/modid/*', 'https://xivmodarchive.com/modid/*']
}));
chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  let page;
  try { page = await chrome.tabs.sendMessage(tab.id, {type: 'page'}); } catch { return; }
  const image = await picture(info.srcUrl);
  const say = text => chrome.tabs.sendMessage(tab.id, {type: 'say', text}).catch(() => {});
  if (!image) return say('这张图取不到，换一张，或右键复制后到星匣里粘贴');
  say(await send('/cover', {image, ...details(page)}) ? '已交给星匣' : '星匣没开，等它打开后会自动传过去');
});
