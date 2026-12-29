const fs = require('node:fs');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const source = fs.readFileSync('extension/detect.js','utf8');
const manifest = JSON.parse(fs.readFileSync('extension/manifest.json','utf8'));
assert(!manifest.host_permissions && !manifest.background);
const elements = [
  {tagName:'IFRAME',dataset:{},src:'https://player.vimeo.com/video/10001'},
  {tagName:'DIV',dataset:{vimeoId:'10001'}},
  {tagName:'VIDEO',dataset:{},currentSrc:'blob:https://example.org/1234'},
  {tagName:'SOURCE',dataset:{},src:'../movie.webm'},
  {tagName:'IFRAME',dataset:{},src:'https://www.youtube.com/embed/abcdefg'},
];
const entries = [
  {name:'https://example.org/media/main.m3u8'},
  {name:'https://cdn.example.org/playlist.mpd'},
  {name:'https://cdn.example.org/movie.m4s',initiatorType:'video'},
  {name:'https://cdn.example.org/intro.mp4?token=test'},
  {name:'https://cdn.example.org/play',contentType:'video/mp4'},
  {name:'https://example.org/movie.webm'},
  {name:'http://127.0.0.1/video.mp4'},
  {name:'https://other.example.org/no.mp4',responseStatus:404},
];
const context={URL,URLSearchParams,location:{hostname:'example.org'},document:{baseURI:'https://example.org/watch/1',querySelectorAll:()=>elements},performance:{getEntriesByType:()=>entries}};
function scan(){return vm.runInNewContext(source+'\ncollectMedia()',context);}
const page = scan();
assert.deepEqual(Array.from(page.items,x=>x.type), ['Vimeo','WEBM','YouTube','HLS','DASH','Media']);
assert.equal(page.items[1].url,'https://example.org/movie.webm');
elements.push({tagName:'VIDEO',mediaKeys:{},dataset:{}});
assert.equal(scan().blocked,true);
assert.equal(scan().items.length,0);
console.log('OK active-tab helper detects player and resource entries, deduplicates and filters protected or private links');

const toDownverse = vm.runInNewContext(source+'\nlinkForDownverse',context);
assert.equal(toDownverse(page.items[0],'https://example.org/watch?lesson=42#chapter'),'https://example.org/watch?lesson=42');
assert.equal(toDownverse(page.items[0],'https://example.org/watch?access_token=private'),page.items[0].url);
assert.equal(toDownverse(page.items[1],'https://example.org/watch'),page.items[1].url);
console.log('OK Vimeo helper keeps the page and omits sensitive tab addresses');

const transfer = vm.runInNewContext(source+'\nplayerForDownverse',context);
const best = vm.runInNewContext(source+'\nuniqueVideo',context);
assert.equal(transfer(page.items[0],'https://example.org/unit/6?token=private#part'),'yt-dlp --referer "https://example.org/unit/6" "https://player.vimeo.com/video/10001"');
assert.equal(transfer(page.items[0],'https://vimeo.com/10001'),page.items[0].url);
assert.equal(best(page.items),null);
assert.equal(best([page.items[0],{url:'https://example.org/ads/preview.mp4',type:'MP4'}]),page.items[0]);
console.log('OK exact player transfer with clean source and conservative preselection');
elements.pop();
elements.push({tagName:'DIV',dataset:{},shadowRoot:{querySelectorAll:()=>[{tagName:'VIDEO',dataset:{},baseURI:'https://example.org/lessons/',src:'unit.mp4'}]}});
assert.equal(scan().items.some(x=>x.url==='https://example.org/lessons/unit.mp4'),true);
console.log('OK resolve a nested player against the correct document');

// Run the popup against a synthetic active tab. Opening must never write the clipboard.
(async()=>{
  const make=()=>({
    children:[],dataset:{},value:'',
    append(...nodes){this.children.push(...nodes);},
    replaceChildren(){this.children=[];},
    querySelectorAll(selector){
      const inputs=this.children.map(row=>row.children[0]);
      return selector==='input:checked'?inputs.filter(node=>node.checked):inputs;
    }
  });
  const controls=new Map();
  function control(id){if(!controls.has(id))controls.set(id,make());return controls.get(id);}
  let result={items:[page.items[0]]}, copies=[], scans=0;
  const popup={
    URL,URLSearchParams,
    document:{querySelector:control,createElement:make},
    navigator:{clipboard:{writeText:async value=>copies.push(value)}},
    chrome:{
      tabs:{query:async()=>[{id:9,url:'https://example.org/unit/6?token=private#part'}]},
      scripting:{executeScript:async({target})=>{assert.equal(target.tabId,9);scans++;return [{result}];}},
      storage:{session:{get:async()=>({}),set:async()=>{}}}
    }
  };
  await vm.runInNewContext(source+'\n'+fs.readFileSync('extension/popup.js','utf8'),popup);
  assert.equal(scans,1);assert.equal(copies.length,0);
  assert.equal(control('#results').querySelectorAll('input:checked').length,1);
  await control('#direct').onclick();
  assert.deepEqual(copies,['yt-dlp --referer "https://example.org/unit/6" "https://player.vimeo.com/video/10001"']);
  result=page;await control('#find').onclick();
  assert.equal(control('#results').querySelectorAll('input:checked').length,0);
  result={blocked:true,items:[]};await control('#find').onclick();
  assert.equal(control('#found').hidden,true);assert.equal(control('#results').children.length,0);
  console.log('OK opening the helper scans once, offers one match and copies only on request');
})().catch(error=>{console.error(error);process.exitCode=1;});
