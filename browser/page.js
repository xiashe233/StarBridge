const ID = /\/modid\/(\d+)/;
const plain = s => (s || '').normalize('NFKC').toLowerCase().replace(/[^\p{L}\p{N}]+/gu, '');
// Our own badge may sit inside a heading and must not become part of its name.
const text = e => {
  let words = e?.innerText || e?.textContent || '';
  for (const own of e?.querySelectorAll?.('.star-badge') || []) words = words.replace(own.textContent, '');
  return words.replace(/\s+/g, ' ').trim();
};
const here = () => ID.exec(location.pathname)?.[1];

function bigPicture() {
  let best = null, size = 0;
  for (const img of document.images) {
    const box = img.getBoundingClientRect();
    const area = box.width * box.height;
    // The main picture sits near the top and is far larger than the thumbnails below it.
    if (box.top + scrollY < 1600 && box.width > 200 && area > size * 1.2) { best = img; size = area; }
  }
  return best?.currentSrc || best?.src || document.querySelector('meta[property="og:image"]')?.content || '';
}
function affects() {
  const walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  while (walk.nextNode()) {
    if (!/affects\s*(\/|and|&)?\s*(replaces)?\s*:?/i.test(walk.currentNode.data) || walk.currentNode.data.length > 60) continue;
    let box = walk.currentNode.parentElement;
    for (let i = 0; i < 3 && box; i++, box = box.parentElement) {
      const rest = text(box).replace(/^.*?affects\s*(\/|and|&)?\s*(replaces)?\s*:?\s*/i, '');
      if (rest) return rest.slice(0, 800);
    }
  }
  return '';
}
function page() {
  const heading = [...document.querySelectorAll('h1,h2')].find(h => text(h) && !/xiv ?mod ?archive/i.test(text(h)));
  const title = text(heading) || (document.querySelector('meta[property="og:title"]')?.content || document.title).replace(/\s*[|\-–]\s*XIV ?Mod ?Archive.*$/i, '').trim();
  const by = [...document.querySelectorAll('a[href*="/user/"]')].find(a => text(a) && !a.closest('nav,header'));
  return {url: location.origin + '/modid/' + here(), title, author: text(by), affects: affects(), image: bigPicture()};
}

document.addEventListener('click', event => {
  if (!here()) return;
  const target = event.target.closest?.('a,button');
  if (!target || target.closest('.star-badge')) return;
  const link = target.getAttribute('href') || '';
  const away = /^https?:/i.test(target.href || '') && new URL(target.href).hostname !== location.hostname;
  if (/download/i.test(text(target) + ' ' + link + ' ' + target.id + ' ' + target.className) || /\.(pmp|ttmp2|zip|rar|7z)(\?|$)/i.test(link) || away && !target.closest('nav,header,footer'))
    chrome.runtime.sendMessage({type: 'click', page: page()}).catch(() => {});
}, true);

let known = {mods: [], live: false};
// 'yes' needs the page number. A match by name and author is only a guess the user can confirm.
function match(id, title, author) {
  const sure = known.mods.find(m => m.id === id);
  if (sure) return ['yes', sure];
  const name = plain(title), by = plain(author);
  if (name.length < 5) return null;
  const guess = known.mods.find(m => !m.id && plain(m.name).length >= 5 && plain(m.name) === name && (!by || !plain(m.author) || by.includes(plain(m.author)) || plain(m.author).includes(by)));
  return guess ? ['maybe', guess] : null;
}
function badge(kind, mod, big) {
  const e = document.createElement('span');
  e.className = 'star-badge ' + kind + (big ? ' big' : '');
  e.textContent = kind === 'yes' ? '已安装' : '可能已装';
  e.title = '星匣：' + mod.name + (known.live ? '' : '\n星匣没开，这是上一次的记录');
  if (kind === 'maybe' && big) {
    e.title += '\n点一下确认就是这个';
    e.addEventListener('click', async event => {
      event.preventDefault(); event.stopPropagation();
      if (!confirm('电脑里的「' + mod.name + '」就是这个模组吗？')) return;
      const ok = await chrome.runtime.sendMessage({type: 'confirm', folder: mod.folder, page: page()});
      if (ok) { mod.id = here(); mark(true); } else say('星匣没开，打开游戏和星匣后再点');
    });
  }
  return e;
}
function mark(again) {
  if (again) { document.querySelectorAll('.star-badge').forEach(e => e.remove()); document.querySelectorAll('[data-star]').forEach(e => delete e.dataset.star); }
  if (here() && !document.querySelector('.star-badge.big')) {
    const info = page(), hit = match(here(), info.title, info.author);
    const heading = [...document.querySelectorAll('h1,h2')].find(h => text(h) === info.title);
    if (hit && heading) heading.append(badge(hit[0], hit[1], true));
  }
  for (const link of document.querySelectorAll('a[href*="/modid/"]')) {
    const id = ID.exec(link.getAttribute('href'))?.[1];
    if (!id || id === here() || link.dataset.star || !link.querySelector('img')) continue;
    link.dataset.star = '1';
    // Listings show the name inside the link or right beside it.
    const lines = (link.innerText || '').split('\n').concat([...(link.parentElement?.querySelectorAll('a[href*="/modid/' + id + '"],h1,h2,h3,h4,h5') || [])].map(text), link.querySelector('img')?.alt || '', link.title || '');
    let hit = null;
    for (const line of lines) if (hit = match(id, line, '')) break;
    if (!hit) continue;
    if (getComputedStyle(link).position === 'static') link.style.position = 'relative';
    if (getComputedStyle(link).display === 'inline') link.style.display = 'inline-block';
    link.append(badge(hit[0], hit[1], false));
  }
}
function say(words) {
  document.querySelector('.star-say')?.remove();
  const e = document.createElement('div');
  e.className = 'star-say'; e.textContent = '星匣   ' + words;
  document.body.append(e);
  setTimeout(() => e.remove(), 4500);
}
chrome.runtime.onMessage.addListener((message, _, reply) => {
  if (message.type === 'page') reply(page());
  if (message.type === 'say') say(message.text);
});

async function refresh() {
  try { known = await chrome.runtime.sendMessage({type: 'installed'}); mark(true); } catch {}
}
let wait;
new MutationObserver(changes => {
  if (changes.every(c => [...c.addedNodes].every(n => n.nodeType !== 1 || n.matches('.star-badge,.star-say')))) return;
  clearTimeout(wait); wait = setTimeout(() => mark(false), 400);
}).observe(document.body, {childList: true, subtree: true});
document.addEventListener('visibilitychange', () => { if (!document.hidden) refresh(); });
refresh();
