// A Vimeo embed can require its containing page. Keep the page when it is
// safe to add to the user's list and let Downverse find the player on that page.
function linkForDownverse(item, tabUrl) {
  if (item.type !== 'Vimeo') return item.url;
  let page;
  try { page = new URL(tabUrl); } catch { return item.url; }
  if (!/^https?:$/.test(page.protocol) || page.username || page.password || /(^|\.)vimeo\.com$/i.test(page.hostname)) return item.url;
  if ([...page.searchParams.keys()].some(k => /^(?:access_token|id_token|refresh_token|token|key|signature|sig|jwt|password|session(?:id)?|auth|policy|code|hdnts|hdnea|x-amz-.+|x-goog-.+)$/i.test(k))) return item.url;
  page.hash = '';
  return page.href;
}
// Copy the exact selected player with its actual referring page, even on
// a dynamic site that the public page scanner cannot render. The desktop app
// treats this as input data. No cookies, query strings or hashes from the referring page.
function playerForDownverse(item, tabUrl) {
  const page = new URL(tabUrl), media = new URL(item.url);
  if (!/^https?:$/.test(page.protocol) || page.username || page.password ||
      page.protocol === 'https:' && media.protocol !== 'https:' ||
      page.origin + page.pathname === media.origin + media.pathname ||
      /(^|\.)(youtube\.com|youtu\.be|vimeo\.com)$/i.test(page.hostname)) return item.url;
  const parent = page.origin + page.pathname;
  if (parent.length > 16000 || /["\r\n]/.test(item.url)) return item.url;
  return 'yt-dlp --referer "' + parent + '" "' + media.href + '"';
}
function uniqueVideo(items) {
  const clear = items.filter(item => !/\/(ads?|preroll|trailer|preview|teaser|promo)[./_-]/i.test(new URL(item.url).pathname));
  if (clear.length !== 1 || new URL(clear[0].url).searchParams.has('list') || /^(mp3|m4a|ogg|opus|wav|flac|aac)$/i.test(clear[0].type)) return null;
  return clear[0];
}
// Runs only in the active tab while the user opens or refreshes the popup.
function collectMedia() {
  const found = new Map();
  function add(raw, origin, media = false, contentType = '', base = document.baseURI) {
    if (!raw || raw.length > 8192 || found.size >= 150) return;
    let u;
    try { u = new URL(raw, base); } catch { return; }
    if (!/^https?:$/.test(u.protocol) || u.username || u.password) return;
    if ([...u.searchParams.keys(), ...new URLSearchParams(u.hash.slice(1)).keys()].some(k => /^(?:access_token|id_token|refresh_token|code|token|key|signature|sig|jwt|password|session(?:id)?|auth|policy|hdnts|hdnea|x-amz-.+|x-goog-.+)$/i.test(k))) return;
    const host = u.hostname.toLowerCase(), path = u.pathname;
    if (host !== location.hostname && /^(?:localhost$|127\.|0\.|10\.|172\.(?:1[6-9]|2[0-9]|3[01])\.|192\.168\.|169\.254\.|\[)|\.(?:local|internal|localhost)$/.test(host)) return;
    if (/(^|\.)googlevideo\.com$/.test(host) || /\/videoplayback|\.(?:m4s|ts|cmfa|cmfv|key|vtt|srt|png|jpg|svg|gif|webp|js|css)$|\/(?:init|seg(?:ment)?|chunk|frag(?:ment)?)[-_.]?\d*\.(?:mp4|aac|webm)$/i.test(path)) return;
    let key = u.href.split('#')[0], type = '';
    const vm = path.match(/^\/(?:video\/)?(\d+)(?:\/[\w-]+)?\/?$/);
    if (/(^|\.)vimeo\.com$/.test(host) && vm) { type = 'Vimeo'; key = 'vimeo/' + vm[1]; }
    else if ((/(^|\.)youtube(?:-nocookie)?\.com$/.test(host) && /^\/(?:embed\/|watch$|shorts\/|live\/)/.test(path)) || host === 'youtu.be') type = 'YouTube';
    else if (/(^|\.)dailymotion\.com$/.test(host) && path.includes('/video/')) type = 'Dailymotion';
    else if (/(^|\.)wistia\.(?:com|net)$/.test(host) && path.includes('/embed/')) type = 'Wistia';
    else if (/\.m3u8$/i.test(path) || /mpegurl/i.test(contentType)) type = 'HLS';
    else if (/\.mpd$/i.test(path) || /dash\+xml/i.test(contentType)) type = 'DASH';
    else if (/\.(?:mp4|webm|m4v|mkv|mov|ogv|mp3|opus|wav|flac|aac|m4a|ogg)$/i.test(path)) type = path.split('.').pop().toUpperCase();
    else if (media || /^(?:video|audio)\//.test(contentType)) type = 'Media';
    if (type && !found.has(key)) found.set(key,{url:u.href,type,origin});
  }
  const roots = [document];
  for (let index=0; index<roots.length; index++) {
    const root=roots[index];
    const nodes=root.querySelectorAll('*');
    for (let i=0; i<nodes.length && i<4000 && roots.length<24; i++) {
      const el=nodes[i];
      if (el.shadowRoot) roots.push(el.shadowRoot);
      if (el.tagName === 'IFRAME') {
        try { if (el.contentDocument) roots.push(el.contentDocument); } catch {}
      }
    }
    for (const el of root.querySelectorAll('video,audio,video source,audio source,iframe,embed,object,meta[property^="og:video"],meta[name="twitter:player"],[data-vimeo-id],[data-vimeo-url],[data-video-src],[data-video-url],[data-player-url],[data-embed-url],[data-stream-url],[data-hls],[data-dash]')) {
      if (el.mediaKeys) return {blocked:true,items:[]};
      const media = /^(VIDEO|AUDIO|SOURCE)$/.test(el.tagName);
      const data=el.dataset;
      if (/^\d+$/.test(data.vimeoId)) add('https://player.vimeo.com/video/'+data.vimeoId,'Embed');
      for (const value of [el.currentSrc,el.src,el.data,data.src,data.lazySrc,data.videoSrc,data.videoUrl,data.playerUrl,data.embedUrl,data.embedSrc,data.streamUrl,data.hls,data.dash,data.vimeoUrl,el.content]) {
        if (typeof value === 'string') add(value,'Player',media,el.type || '',el.baseURI);
      }
    }
  }
  for (const r of performance.getEntriesByType('resource')) {
    if (r.responseStatus >= 400) continue;
    add(r.name,'Playback',r.initiatorType === 'video' || r.initiatorType === 'audio',r.contentType || '');
  }
  return {blocked:false,items:[...found.values()]};
}
