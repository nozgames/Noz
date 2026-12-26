// Drives the page For you as the user does, with real clicks and keys, in a hidden browser, on a copy of
// the sample in a temp folder: node tests/drive.mjs [picture.png [a-phones.png]]. Build first (tests/run.sh). 15 seconds.
import { spawn, execFileSync } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
const repo = resolve(fileURLToPath(import.meta.url), '../..');
const dll = join(repo, 'sample/tools/DesignSite/bin/Debug/net11.0/DesignSite.dll');
const browser = ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'].find(existsSync);
const root = mkdtempSync(join(tmpdir(), 'design-drive-'));
cpSync(join(repo, 'sample/design'), join(root, 'design'), { recursive: true, filter: f => !/[\\/]items/.test(f) });
// No chat: nobody is woken by what is answered here.
const env = { ...process.env, DESIGN_ROOT: root, ORCA_AGENT_SESSION_ID: '' };
const tool = (name, args) => { writeFileSync(join(root, 'args.json'), JSON.stringify(args)); return execFileSync('dotnet', [dll, name, '--json', join(root, 'args.json')], { env, windowsHide: true }).toString(); };
const png = join(root, 'before.png'), png2 = join(root, 'now.png');
for (const p of [png, png2]) writeFileSync(p, Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==', 'base64'));
tool('ask', { questions: [
  { id: 'fallen-marble', question: 'Where does a marble that falls off go on?', pick: 'Where it fell', page: 'The push' },
  { id: 'your-marble', question: 'Which marble should be yours at the start?', pick: 'Glass', choices: ['Glass', 'Steel'] }] });
tool('review', { id: 'wide-gutter', title: 'The wider gutter', what: 'The gutter is a third wider.', try: ['$ marbles gutter', 'Push'], page: 'tracks.gutter', pictures: [`${png} -> ${png2} | From above`] });
const site = spawn('dotnet', [dll, '--no-browser', '--idle', '60'], { env, windowsHide: true });
const base = await new Promise((r, no) => { let s = ''; site.stdout.on('data', d => { s += d; const m = /Design site: (\S+)/.exec(s); if (m) r(m[1]); }); site.on('exit', () => no(new Error('the site did not start: ' + s))); });
const profile = join(root, 'browser');
const chrome = spawn(browser, ['--headless=new', '--mute-audio', '--disable-gpu', '--disable-extensions', '--disable-sync', '--disable-background-networking', '--disable-component-update', '--no-default-browser-check', '--remote-debugging-port=0', '--user-data-dir=' + profile, '--no-first-run', '--window-size=1280,900', 'about:blank'], { windowsHide: true });
const ws = await new Promise(r => { let s = ''; chrome.stderr.on('data', d => { s += d; const m = /ws:\/\/\S+/.exec(s); if (m) r(m[0]); }); });
const port = new URL(ws).port;
const page = (await (await fetch(`http://127.0.0.1:${port}/json`)).json()).find(t => t.type === 'page');
const sock = new WebSocket(page.webSocketDebuggerUrl); await new Promise(r => sock.onopen = r);
let n = 0; const wait = new Map(); const errors = [];
sock.onmessage = m => { const d = JSON.parse(m.data); if (d.id) wait.get(d.id)?.(d); if (d.method === 'Runtime.exceptionThrown') errors.push(d.params.exceptionDetails.exception?.description); };
const send = (method, params = {}) => new Promise(r => { wait.set(++n, r); sock.send(JSON.stringify({ id: n, method, params })); });
const js = async e => { const r = await send('Runtime.evaluate', { expression: e, awaitPromise: true, returnByValue: true, userGesture: true }); if (r.result.exceptionDetails) throw new Error(e + ': ' + JSON.stringify(r.result.exceptionDetails.exception?.description)); return r.result.result.value; };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const until = async (what, e) => { for (let i = 0; i < 200; i++) { if (await js(e)) { console.log('ok   ' + what); return; } await sleep(150); } console.log('FAIL ' + what + '  ' + await js("document.body.innerText.slice(0,600)")); process.exitCode = 1; };
const type = text => send('Input.insertText', { text });
const key = async (k, mod = 0) => { for (const t of ['keyDown', 'keyUp']) await send('Input.dispatchKeyEvent', { type: t, key: k, code: k, modifiers: mod, windowsVirtualKeyCode: k === 'Enter' ? 13 : k === 'ArrowRight' ? 39 : 27, text: t === 'keyDown' && k === 'Enter' ? '\r' : undefined }); };
// On a busy PC a picture comes late and moves what is under it: first all that are in sight.
const settled = async () => { for (let i = 0; i < 40 && !await js("document.readyState==='complete' && [...document.images].every(i=>i.complete||!i.checkVisibility()||i.getBoundingClientRect().top>innerHeight*3)"); i++) await sleep(100); };
const click = async sel => { await js(`document.querySelector(${JSON.stringify(sel)}).scrollIntoView({block:'center'})`); await settled(); const b = await js(`(()=>{const e=document.querySelector(${JSON.stringify(sel)});e.scrollIntoView({block:'center'});const r=e.getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]})()`); for (const type of ['mousePressed', 'mouseReleased']) await send('Input.dispatchMouseEvent', { type, x: b[0], y: b[1], button: 'left', clickCount: 1 }); };
const open = async p => { await send('Page.navigate', { url: base + p }); await sleep(700); await settled(); };
const still = `(()=>{const a=[...document.querySelectorAll('article.item')],see=()=>a.map(x=>{const t=x.getBoundingClientRect();return ['.kindof','h3','.about'].map(s=>x.querySelector(s)?.getBoundingClientRect()).filter(Boolean).flatMap(r=>[r.left-t.left,r.top-t.top,r.width,r.height]).map(v=>v.toFixed(1)).join()+getComputedStyle(x.querySelector('summary'),'::before').top}).join('|'),gaps=()=>a.slice(1).map((x,i)=>Math.round(x.getBoundingClientRect().top-a[i].getBoundingClientRect().bottom)).join(),folds=a.map(x=>x.querySelector('.fold')),was=folds.map(f=>f.open);folds.forEach(f=>f.open=false);const s1=see(),g1=gaps();folds.forEach(f=>f.open=true);const s2=see(),g2=gaps();folds.forEach((f,i)=>f.open=was[i]);return s1===s2&&g1===g2})()`;
// DRIVE=desk, held or phone: that part alone, so that they can run at the same time (tests/run.sh).
const part = process.env.DRIVE;
const q = id => `document.getElementById('i-${id}')`;
try {
  await send('Runtime.enable'); await send('Page.enable');
  await open('for-you');
  if (!part || part === 'desk') {
  await until('one is open, the others are lines', "document.querySelectorAll('article .fold[open]').length===1 && document.querySelector('article.waits .fold').open");
  await until('the scroll bar moves nothing when it comes', "(()=>{const h=document.documentElement,m=document.querySelector('main'),at=()=>m.getBoundingClientRect().left+' '+m.getBoundingClientRect().width,s=document.createElement('div');document.querySelectorAll('.fold').forEach(d=>d.dataset.was=d.open?1:'');document.querySelectorAll('.fold').forEach(d=>d.open=false);const short=h.scrollHeight<=h.clientHeight,a=at();s.style.height='3000px';document.body.append(s);const long=h.scrollHeight>h.clientHeight,b=at();s.remove();document.querySelectorAll('.fold').forEach(d=>d.open=!!d.dataset.was);return short&&long&&a===b&&innerWidth>h.getBoundingClientRect().width})()");
  await until('opened, nothing in its line moves, and the space below stays', still);
  await js("document.querySelectorAll('article.waits .fold').forEach(d=>d.open=true)");
  await until('three to answer', "document.querySelectorAll('article.waits').length===3 && document.title.startsWith('(3)')");
  await click('#i-fallen-marble textarea'); await type('half way'); await key('Enter', 8); await type('second line');
  await until('Shift+Enter is a new line', `${q('fallen-marble')}.querySelector('textarea').value==='half way\\nsecond line'`);
  await settled();
  const before = await js(`${q('fallen-marble')}.querySelector('textarea').getBoundingClientRect().top`);
  tool('ask', { id: 'late', question: 'Came in while you type?', pick: 'yes' });
  await until('a new one comes in by itself', `!!${q('late')}`);
  await until('what is typed stays, and its box', `${q('fallen-marble')}.querySelector('textarea').value.includes('second line') && document.activeElement===${q('fallen-marble')}.querySelector('textarea')`);
  const moved = Math.abs(await js(`${q('fallen-marble')}.querySelector('textarea').getBoundingClientRect().top`) - before);
  console.log((moved < 3 ? 'ok   ' : 'FAIL ') + 'the box did not move: ' + moved); if (moved >= 3) process.exitCode = 1;
  await open('for-you');
  await js("document.querySelectorAll('article.waits .fold').forEach(d=>d.open=true)");
  await until('typed words outlive a reload', `${q('fallen-marble')}.querySelector('textarea').value.includes('second line')`);
  await click('#i-fallen-marble textarea'); await key('Enter');
  await until('Enter sends', `${q('fallen-marble')}.classList.contains('answered') && ${q('fallen-marble')}.innerText.includes('second line')`);
  await until('the count goes down', "document.title.startsWith('(3)')");
  await until('answered, it is one line with the answer', `!${q('fallen-marble')}.querySelector('.fold').open && ${q('fallen-marble')}.offsetHeight<60`);
  await click('#i-fallen-marble summary h3');
  await until('a click on the line opens it', `${q('fallen-marble')}.querySelector('.fold').open`);
  await click('#i-fallen-marble button.undo');
  await until('taken back, the words are there again', `${q('fallen-marble')}.classList.contains('waits') && ${q('fallen-marble')}.querySelector('textarea').value.includes('second line')`);
  await click('#i-wide-gutter summary h3'); await click('#i-your-marble summary h3');
  await until('both are folded', `!${q('wide-gutter')}.querySelector('.fold').open && !${q('your-marble')}.querySelector('.fold').open`);
  await click('#i-wide-gutter summary h3'); await click('#i-wide-gutter summary h3'); await open('for-you');
  await until('one folded by hand stays so after a reload', `!${q('wide-gutter')}.querySelector('.fold').open`);
  await click('#i-wide-gutter summary h3');
  await until('and opens again', `${q('wide-gutter')}.querySelector('.fold').open`);
  await js(`${q('your-marble')}.querySelector('.fold').open=true`);
  await click('#i-your-marble .choice:nth-child(2) button');
  await until('a choice is one click', `${q('your-marble')}.innerText.includes('Steel') && ${q('your-marble')}.classList.contains('answered')`);
  await click('#i-wide-gutter a.zoom img');
  await until('a picture opens large', "document.querySelector('#large')?.open && document.querySelector('#large img').src.includes('before')");
  await key('ArrowRight');
  await until('the arrow shows the other', "document.querySelector('#large img').src.includes('now')");
  await until('with its caption', "document.querySelector('#large p').textContent==='Now: From above'");
  await key('Escape');
  await until('Esc closes it', "!document.querySelector('#large').open && !history.state");
  const shut = "!document.querySelector('#large').open && !history.state && location.pathname==='/for-you'";
  await click('#i-wide-gutter a.zoom img');
  await until('with a mouse its X is in the corner', "(()=>{const l=document.querySelector('#large'),r=l.querySelector('[aria-label=Close]').getBoundingClientRect();return l.open&&r.top<40&&r.right>innerWidth-40})()");
  await click('#large img'); await until('a click on it closes it', shut);
  await click('#i-wide-gutter a.zoom img'); await until('open again', "document.querySelector('#large').open");
  await click('#large [aria-label=Close]'); await until('the X closes it', shut);
  // The site was swapped for a newer one: the page is read again, but not under the user's hands.
  await click('#i-wide-gutter textarea'); await type('half a word');
  await js("document.documentElement.dataset.made='older'; window.old=true");
  tool('ask', { id: 'newer', question: 'From the newer site?', pick: 'yes' }); await sleep(4000);
  await until('a page of an older version waits while they write', `window.old && document.activeElement===${q('wide-gutter')}.querySelector('textarea')`);
  await js('document.activeElement.blur()');
  await until('and then reads itself again, with their words', `!window.old && document.readyState==='complete' && !!${q('newer')} && ${q('wide-gutter')}.querySelector('textarea').value==='half a word'`);
  tool('remove', { ids: 'newer' }); await until('gone again', `!${q('newer')}`);
  await js("document.querySelectorAll('article.waits .fold').forEach(d=>d.open=true)");
  await js(`(()=>{const t=${q('wide-gutter')}.querySelector('textarea');t.value='';t.dispatchEvent(new Event('input',{bubbles:true}))})()`);
  await click('#i-wide-gutter textarea');
  await js(`(async()=>{const c=document.createElement('canvas');c.width=c.height=40;const b=await new Promise(r=>c.toBlob(r,'image/png'));const t=new DataTransfer();t.items.add(new File([b],'x.png',{type:'image/png'}));${q('wide-gutter')}.querySelector('textarea').dispatchEvent(new ClipboardEvent('paste',{clipboardData:t,bubbles:true,cancelable:true}));})()`);
  await until('a pasted picture is there', `${q('wide-gutter')}.querySelectorAll('.mine [data-file]').length===1`);
  await type('i left a note'); await click('#i-wide-gutter button.deny');
  await until('denied with words and picture', `${q('wide-gutter')}.innerText.includes('Denied') && ${q('wide-gutter')}.querySelectorAll('.mine img').length===1`);
  await click('#i-late button.pick');
  await until('go with the pick', `${q('late')}.innerText.includes('Your pick: yes')`);
  await js("document.querySelectorAll('article.waits .fold').forEach(d=>d.open=true)");
  // Sounds in a table: nothing is read before one is played, one plays at a time, a click or a key goes to the other.
  const sound = n => `document.querySelectorAll('td button.play')[${n}]`, plays = (...on) => `[...document.querySelectorAll('td button.play')].map(b=>+b.matches('.on')).join('')==='${on.join('')}'`;
  const heard = "[...document.querySelectorAll('audio')].filter(a=>!a.paused).length", press = n => js(`${sound(n)}.id='press${n}'`).then(() => click('#press' + n));
  await open('play/everything');
  await until('no sound is read with its page', "document.querySelectorAll('td button.play').length===4 && !document.querySelector('audio') && !performance.getEntriesByType('resource').some(r=>r.name.endsWith('.wav'))");
  await press(2);
  await until('a click plays it, and its button stops it', `${plays(0, 0, 1, 0)} && ${heard}===1 && ${sound(2)}.ariaLabel.startsWith('Stop Roll, Now') && ${sound(2)}.querySelector('i').offsetWidth>0`);
  await press(3); await until('another stops the first', `${plays(0, 0, 0, 1)} && ${heard}===1`);
  await key('ArrowRight'); await until('an arrow key goes to the one beside it', `${plays(0, 0, 1, 0)} && ${heard}===1 && document.activeElement===${sound(2)}`);
  await press(2); await until('a second click stops it', `${plays(0, 0, 0, 0)} && ${heard}===0`);
  await press(0); await until('at its end it is as before', `${plays(0, 0, 0, 0)} && ${sound(0)}.ariaLabel.startsWith('Play Bump, Now')`);
  await until('only what was played, and beside it, is read', "document.querySelectorAll('audio').length===4 && document.querySelectorAll('p audio').length===0");
  await until('it is no higher than a line and a half', `${sound(0)}.offsetHeight<=1.5*parseFloat(getComputedStyle(${sound(0)}.closest('td')).lineHeight)`);
  // The agents' list: the same cards, only read.
  const left = join(root, 'artifacts/notes/one');
  mkdirSync(left, { recursive: true }); cpSync(png, join(left, 'marked.png')); writeFileSync(join(left, 'state.json'), '{ "text": "The gutter is too dark" }'); writeFileSync(join(left, 'note.md'), 'The gutter is too dark');
  tool('todo', { text: 'Tune the push', page: 'The push' });
  await open('for-agents');
  const note = '.item.feedback';
  await until('a note from the game comes in by itself', `document.querySelector('${note} .fold:not([open])') && document.querySelector('.item.todo')`);
  await until('it opens as a question does, and nothing moves', still);
  await click(note + ' summary h3');
  await until('a click opens it to its picture', `document.querySelector('${note} .fold').open && document.querySelector('${note} a.zoom img').offsetHeight > 0`);
  tool('todo', { text: 'Round the edges', page: 'The push' });
  await until('a new todo comes in, and what is open stays open', `document.querySelectorAll('.item.todo').length===2 && document.querySelectorAll('.fold[open]').length===1 && document.querySelector('${note} .fold').open`);
  }
  if (!part || part === 'held') {
  // An agent changes, finishes or removes what the user is at: it stays under their hands, and what they send arrives.
  const at = async id => { await js(`${q(id)}.querySelector('.fold').open=true`); await click(`#i-${id} textarea`); };
  const held = id => `document.activeElement===${q(id)}?.querySelector('textarea')`;
  tool('ask', { questions: [{ id: 'closing', question: 'Finished while you are at it?', pick: 'yes' }, { id: 'leaving', question: 'Removed while you are at it?', pick: 'yes' }, { id: 'changing', question: 'Changed while you are at it?', pick: 'yes' }] });
  await open('for-you');
  await at('closing');
  tool('finish', { ids: 'closing', result: 'You said it in the chat' });
  await until('a finished one stays while its box has the focus, and says who closed it', `${held('closing')} && /Closed by .*You said it in the chat/.test(${q('closing')}.querySelector('.notice')?.innerText)`);
  await type('but one thing more'); await sleep(3500);
  await until('it stays while they type', `${held('closing')} && ${q('closing')}.querySelector('textarea').value==='but one thing more'`);
  await key('Enter');
  await until('what they send arrives, and is seen to go', `${q('closing')}.classList.contains('answered') && ${q('closing')}.innerText.includes('one thing more')`);
  console.log(tool('find', { words: 'Finished while', state: 'all' }).includes('but one thing more') ? 'ok   the agents find it' : (process.exitCode = 1, 'FAIL the agents do not find it'));
  await at('leaving'); await type('no, keep it');
  tool('remove', { ids: 'leaving' });
  await until('a removed one stays with the words', `${held('leaving')} && ${q('leaving')}.querySelector('.notice')?.innerText.includes('removed') && ${q('leaving')}.querySelector('textarea').value==='no, keep it'`);
  await key('Enter');
  await until('it says that it went', `${q('leaving')}.innerText.includes('Sent to the agents')`);
  console.log(tool('find', { kind: 'feedback' }).includes('no, keep it') ? 'ok   it is a note for the agents' : (process.exitCode = 1, 'FAIL no note for the agents'));
  await at('changing'); await type('half a thought');
  tool('ask', { id: 'changing', question: 'Changed now?', pick: 'no' });
  await until('a changed one stays, and says so', `${held('changing')} && ${q('changing')}.innerText.includes('An agent changed this') && ${q('changing')}.innerText.includes('Changed while')`);
  await click('#i-changing button.show');
  await until('shown, it is the new one with their words', `${held('changing')} && ${q('changing')}.innerText.includes('Changed now?') && ${q('changing')}.querySelector('textarea').value==='half a thought'`);
  await key('Enter');
  await until('and is answered', `${q('changing')}.classList.contains('answered')`);
  }
  if (!part || part === 'phone') {
  await open('for-you');
  await js("document.querySelectorAll('article.waits .fold').forEach(d=>d.open=true)");
  // On a phone: nothing is wider than it, and what is touched is big enough.
  tool('review', { id: 'on-the-phone', title: 'A long name of something that was made to be looked at', what: 'It was made.', try: ['$ marbles phone', 'Push'], page: 'tracks.gutter', pictures: [png] });
  await send('Emulation.setDeviceMetricsOverride', { width: 390, height: 844, deviceScaleFactor: 2, mobile: true });
  await send('Emulation.setTouchEmulationEnabled', { enabled: true });
  for (const p of ['', 'for-agents', 'status', 'style', 'play', 'play/everything', 'tracks', 'for-you']) {
    await open(p);
    await js("document.querySelectorAll('.fold').forEach(d=>d.open=true)");
    await until('a phone holds the page /' + p, "innerWidth===390 && document.documentElement.scrollWidth<=390");
  }
  await open('status');
  await until('a table that goes on fades out on that side', "(()=>{const t=document.querySelector('table.status');return t.scrollWidth>t.clientWidth+2 && t.matches('.moreright:not(.moreleft)')})()");
  await js("document.querySelector('table.status').scrollLeft=9999");
  await until('at its end it fades on the other', "document.querySelector('table.status').matches('.moreleft:not(.moreright)')");
  await open('for-you');
  await js("document.querySelectorAll('.fold').forEach(d=>d.open=true)");
  await until('its boxes do not enlarge the page, its buttons fit a finger', "[...document.querySelectorAll('article.waits textarea')].every(t=>parseFloat(getComputedStyle(t).fontSize)>=16) && [...document.querySelectorAll('article.waits .answer button')].filter(b=>b.offsetHeight).every(b=>b.offsetHeight>=40)");
  // A picture on a phone: large over the page, and every way out of it.
  tool('ask', { id: 'which-gutter', question: 'Which gutter?', pick: 'a', choices: ['a', 'b', 'c'].map(name => ({ name, picture: join(repo, 'sample/design/images/play.everything/gutter-now.png') })) });
  await open('for-you');
  const asks = q('which-gutter'), large = "document.querySelector('#large')";
  const isOpen = name => `${large}?.open && ${large}.querySelector('p').textContent==='${name}'`, isShut = `!${large}.open && !history.state && location.pathname==='/for-you'`;
  const touch = (type, ...points) => send('Input.dispatchTouchEvent', { type, touchPoints: points.map(([x, y], id) => ({ x, y, id })) });
  const tapAt = async (x, y) => { await touch('touchStart', [x, y]); await touch('touchEnd'); };
  const swipe = async to => { await touch('touchStart', [195, 350]); for (const f of [.3, .6, 1]) await touch('touchMove', [195 + to * f, 350]); await touch('touchEnd'); };
  await js(`${asks}.querySelector('.fold').open=true`);
  await click('#i-which-gutter textarea'); await type('begun');
  const steps = await js('history.length'), first = '#i-which-gutter .choice a.zoom', was = await js(`document.querySelector('${first}').scrollIntoView({block:'center'}),scrollY`);
  await click(first);
  await until('a picture opens large on a phone', isOpen('a'));
  await until('its X is big, and where a thumb is', `(()=>{const r=${large}.querySelector('[aria-label=Close]').getBoundingClientRect();return r.height>=48&&r.width>=48&&r.top>innerHeight*.75&&r.bottom<=innerHeight})()`);
  await swipe(-120); await until('a swipe shows the next', isOpen('b'));
  await swipe(120); await until('and back', isOpen('a'));
  await touch('touchStart', [150, 350], [240, 350]); for (const d of [20, 50, 80]) await touch('touchMove', [150 - d, 350], [240 + d, 350]); await touch('touchEnd');
  await until('two fingers enlarge it, and it stays', isOpen('a') + ` && ${large}.querySelector('img').getBoundingClientRect().width>innerWidth*1.5 && visualViewport.scale===1`);
  await js('history.back()');
  await until("the phone's Back closes it, not the page", isShut);
  await click(first); await until('open again, at its size', isOpen('a') + ` && ${large}.querySelector('img').getBoundingClientRect().width<=innerWidth`);
  await click('#large [aria-label=Close]'); await until('the X closes it', isShut);
  await click(first); await until('and again', isOpen('a'));
  await tapAt(195, 30); await until('a tap beside it closes it', isShut);
  await until('nothing was chosen, the text is there, the page where it was', `!${asks}.querySelector('[aria-pressed=true]') && ${asks}.classList.contains('waits') && ${asks}.querySelector('textarea').value==='begun' && history.length<=${steps + 1} && Math.abs(scrollY-${was})<2`);
  await until('a picture and its button are apart', `[...${asks}.querySelectorAll('.choice')].every(c=>c.querySelector('button').getBoundingClientRect().top-c.querySelector('a').getBoundingClientRect().bottom>=16)`);
  await click(first); await until('open before a reload', isOpen('a'));
  await send('Page.reload'); await sleep(900);
  await until('a reload leaves the page alone', `!${large} && !history.state && ${asks}.querySelector('textarea').value==='begun'`);
  await js("document.querySelectorAll('.fold').forEach(d=>d.open=true)");
  // Not localhost, so no clipboard of the browser's own.
  await js("Object.defineProperty(navigator,'clipboard',{value:undefined,configurable:true});document.addEventListener('copy',()=>window.copied=String(document.activeElement.value))");
  await click('#i-on-the-phone button.copy');
  await until('a command is copied without the clipboard', "window.copied==='marbles phone'");
  if (process.argv[3]) writeFileSync(process.argv[3], Buffer.from((await send('Page.captureScreenshot', { captureBeyondViewport: true })).result.data, 'base64'));
  const tap = async sel => { const b = await js(`(()=>{const e=document.querySelector('${sel}');e.scrollIntoView({block:'center'});const r=e.getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]})()`); await send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: b[0], y: b[1] }] }); await send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] }); };
  await tap('#i-on-the-phone textarea'); await type('good');
  await tap('#i-on-the-phone button.accept');
  await until('a tap accepts, with the words', `${q('on-the-phone')}.innerText.includes('Accepted') && ${q('on-the-phone')}.innerText.includes('good')`);
  if (process.argv[2]) writeFileSync(process.argv[2], Buffer.from((await send('Page.captureScreenshot', { captureBeyondViewport: true })).result.data, 'base64'));
  }
  if (errors.length) process.exitCode = 1;
  console.log(errors.length ? 'FAIL errors in the page: ' + errors.join('\n') : 'ok   no script errors');
} catch (e) {
  // The exit below would swallow it.
  console.log('FAIL ' + (e.stdout ?? '') + (e.stack ?? e)); process.exitCode = 1;
} finally {
  sock.close(); chrome.kill(); site.removeAllListeners('exit'); site.kill();
  await sleep(500);
  try { rmSync(root, { recursive: true, force: true, maxRetries: 5 }); } catch { }
  process.exit();
}
