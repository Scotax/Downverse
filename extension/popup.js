const box = document.querySelector('#links');
const statusLine = document.querySelector('#status');
function urls(text) {
  return [...new Set(text.split(/\s+/).filter(item => {
    try {
      const link = new URL(item);
      return ['https:', 'http:'].includes(link.protocol) && !link.username && !link.password;
    } catch { return false; }
  }))];
}
let generation = 0;
const save = () => chrome.storage.session.set({ batch: box.value });
chrome.storage.session.get('batch').then(data => {box.value = data.batch || '';});
box.oninput = save;
document.querySelector('#add').onclick = async () => {
  const [tab] = await chrome.tabs.query({active: true, currentWindow: true});
  const links = urls(box.value + '\n' + tab.url);
  box.value = links.join('\n');
  await save();
  statusLine.textContent = links.length + ' links collected in this session.';
};
document.querySelector('#clear').onclick = async () => {
  generation++;
  box.value = '';
  results.replaceChildren();actions.hidden = true;
  await save();
  statusLine.textContent = 'Collection cleared.';
};
document.querySelector('#copy').onclick = async () => {
  const links = urls(box.value);
  if (!links.length) {statusLine.textContent = 'Add a web page first.'; return;}
  await navigator.clipboard.writeText(links.join('\n'));
  statusLine.textContent = 'Copied. Open Downverse and paste into Downloads.';
};

const results = document.querySelector('#results');
const actions = document.querySelector('#found');
const find = document.querySelector('#find');
find.onclick = async () => {
  const id = ++generation;
  statusLine.textContent = 'Looking for videos in this tab…';
  results.replaceChildren();
  actions.hidden = true;
  find.disabled = true;
  try {
    const [tab] = await chrome.tabs.query({active:true,currentWindow:true});
    if (!tab || !/^https?:\/\//i.test(tab.url || '')) throw Error();
    const [{result}] = await chrome.scripting.executeScript({target:{tabId:tab.id},func:collectMedia});
    if (id !== generation) return;
    if (result.blocked) {
      statusLine.textContent = 'Protected playback detected. No links were collected.';
      return;
    }
    const best = uniqueVideo(result.items);
    for (const item of result.items) {
      const row = document.createElement('label');
      const check = document.createElement('input');
      check.type = 'checkbox';
      check.value = linkForDownverse(item, tab.url);
      check.checked = item === best;
      check.dataset.transfer = playerForDownverse(item,tab.url);
      const tag = document.createElement('strong');
      tag.textContent = check.value === item.url ? item.type : 'Vimeo page';
      const link = document.createElement('span');
      const url = new URL(item.url);
      link.textContent = url.host + url.pathname;
      row.title = item.origin + ' · ' + link.textContent;
      row.append(check,tag,link);
      results.append(row);
    }
    actions.hidden = !result.items.length;
    statusLine.textContent = best ? 'Video selected. Copy selected, then paste into Downverse.'
      : result.items.length ? result.items.length+' found. Choose a video and click Copy selected.'
      : 'No video yet. Start playback, then choose Scan again.';
  } catch { if (id === generation) statusLine.textContent = 'This tab cannot be scanned. Try pasting its page link in Downverse.'; }
  finally { find.disabled = false; }
};
document.querySelector('#direct').onclick = async () => {
  const chosen=[...results.querySelectorAll('input:checked')].map(el=>el.dataset.transfer);
  if (!chosen.length) {statusLine.textContent='Select a player first.';return;}
  try {
    await navigator.clipboard.writeText(chosen.join('\n'));
    statusLine.textContent='Copied. Paste into Downverse to fill the video and page fields.';
  } catch {statusLine.textContent='Clipboard busy. Try copying again.';}
};
document.querySelector('#all').onclick = () => {
  const boxes = [...results.querySelectorAll('input')];
  const on = boxes.some(item => !item.checked);
  boxes.forEach(item => item.checked = on);
};
document.querySelector('#append').onclick = async () => {
  const selected = [...results.querySelectorAll('input:checked')].map(el => el.value);
  box.value = urls([box.value,...selected].join('\n')).join('\n');
  await save();
  statusLine.textContent = [...results.querySelectorAll('input:checked')].some(el => el.nextElementSibling.textContent === 'Vimeo page')
    ? 'Page added. Paste it into Downloads for automatic detection. For a player loaded after sign-in, use Copy selected.'
    : 'Choose Copy for Downverse, then paste into Downloads.';
};

// Opening the popup grants access only to this tab.
find.onclick();
