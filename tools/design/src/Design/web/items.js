// What is asked of the user, wherever it stands (/for-you, and the page it is about).
// An answer goes the moment it is given. What is typed stays in this browser until then, so
// that nothing is lost when the site is being swapped. What an agent adds comes in by itself; what
// is being written stays as it is, and nothing jumps away from under the mouse.
(() => {
  const $ = (s, root = document) => root.querySelector(s);
  const $$ = (s, root = document) => [...root.querySelectorAll(s)];
  const cards = (root = document) => $$('article.item', root);
  // Those asked of the user; the rest are the agents' (.inbox), which look the same and are only read.
  const entries = () => cards().filter(i => i.closest('.asked'));
  const box = item => $('textarea', item);
  const say = (item, text) => { $('.problem', item).textContent = text; };

  // --- what is typed, kept ---
  const kept = item => `item/${item.dataset.id}/${item.dataset.round}`;
  const chosen = item => $('button.choose[aria-pressed="true"]', item)?.dataset.choice ?? '';
  const mine = item => $$('.mine [data-file]', item).map(p => p.dataset.file);
  const begun = item => !!box(item) && (box(item).value.trim() !== '' || chosen(item) !== '' || mine(item).length > 0);
  function keep(item) {
    if (begun(item)) localStorage.setItem(kept(item), JSON.stringify({ text: box(item).value, chosen: chosen(item), mine: mine(item) }));
    else localStorage.removeItem(kept(item));
  }
  const grow = t => { t.style.height = 'auto'; if (t.scrollHeight) t.style.height = t.scrollHeight + 'px'; };
  // Opened or folded by the user, it stays so in this browser; answered, it folds by itself.
  const fold = item => `fold/${item.dataset.id}/${item.dataset.round}/${box(item) ? 'waits' : 'answered'}`;
  document.addEventListener('click', e => {
    const head = e.target.closest('details.fold > summary');
    if (head && !e.target.closest('a')) localStorage.setItem(fold(head.closest('article.item')), head.parentElement.open ? 'shut' : 'open');
  });
  document.addEventListener('toggle', e => {
    const item = e.target.closest?.('article.item');
    if (item && box(item)) grow(box(item));
  }, true);
  // One that has just come onto the page gets back what this browser holds of it.
  function ready(item) {
    item._looks = looks(item);
    const as = localStorage.getItem(fold(item));
    if (as) $('details.fold', item).open = as === 'open';
    if (!box(item)) return;
    let had = null;
    try { had = JSON.parse(localStorage.getItem(kept(item))); } catch { }
    if (had) {
      box(item).value = had.text ?? '';
      $$('button.choose', item).forEach(b => b.setAttribute('aria-pressed', String(b.dataset.choice === had.chosen)));
      for (const file of had.mine ?? []) thumb(item, file);
    }
    grow(box(item));
  }
  function thumb(item, file) {
    const span = document.createElement('span');
    span.dataset.file = file;
    span.innerHTML = '<a class="zoom"><img alt=""></a><button type="button" class="unpaste" title="Take it out">&times;</button>';
    $('a', span).href = $('img', span).src = `/items/${item.dataset.id}/${file}`;
    $('.mine', item).append(span);
  }

  // --- answering ---
  async function post(url, body) {
    let res;
    try { res = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body ?? {}) }); }
    catch { throw new Error('The site does not answer. What you wrote is kept: try again in a moment.'); }
    if (!res.ok) throw new Error(await res.text());
    return res;
  }

  async function answer(item, what) {
    if (item._sending) return;
    const text = box(item).value;
    if (what === 'own' && !text.trim() && mine(item).length === 0) { box(item).focus(); return say(item, chosen(item) ? '' : 'Nothing written yet'); }
    if (what === 'accept' && $('button.choose', item) && !chosen(item)) return say(item, 'Choose one first');
    item._sending = true;
    $$('.answer button', item).forEach(b => b.disabled = true);
    try {
      // "Go with your pick" with words typed: both go.
      const res = await post(`/api/answer/${item.dataset.id}`, { round: +item.dataset.round, answer: what, chosen: chosen(item), text, pictures: mine(item), title: $('h3', item).textContent });
      localStorage.setItem('was/' + kept(item), JSON.stringify({ text, chosen: chosen(item), mine: mine(item) }));
      localStorage.removeItem(kept(item));
      item._done = true;
      // It was removed, so nothing comes in its place: it says itself that it went.
      if (res.status === 202) { item._gone = true; $('.answer', item).textContent = await res.text(); }
      await look(true);
      next(item.id);
    } catch (e) { say(item, e.message); }
    item._sending = false;
    $$('.answer button', item).forEach(b => b.disabled = false);
  }

  // On the home network the page has no clipboard of its own (a browser gives it to this PC's and https only): the old way.
  async function copy(text) {
    if (navigator.clipboard) return navigator.clipboard.writeText(text);
    const t = document.createElement('textarea');
    t.value = text; t.readOnly = true; t.style.cssText = 'position:fixed;opacity:0';
    document.body.append(t); t.select(); document.execCommand('copy'); t.remove();
  }

  // Answered, the next one that waits opens, unless one is open already.
  const fresh = item => item.classList.contains('waits');
  const isOpen = item => $('details.fold', item).open;
  function next(id) {
    const all = entries(), at = all.findIndex(i => i.id === id);
    if (all.some(i => fresh(i) && isOpen(i))) return;
    const to = [...all.slice(at + 1), ...all.slice(0, Math.max(at, 0))].find(fresh);
    if (!to) return;
    $('details.fold', to).open = true;
    localStorage.removeItem(fold(to));
    if (to.getBoundingClientRect().bottom > innerHeight || to.getBoundingClientRect().top < 0) to.scrollIntoView({ block: 'start' });
  }

  async function undo(item) {
    try {
      await post(`/api/answer/${item.dataset.id}/undo/${item.dataset.round}`);
      const was = localStorage.getItem('was/' + kept(item));
      if (was) localStorage.setItem(kept(item), was);
      await look(true);
      const again = document.getElementById(item.id);
      $('details.fold', again).open = true;
      if (box(again)) box(again).focus();
    } catch (e) { say(item, e.message); await look(true); }
  }

  document.addEventListener('click', async e => {
    const button = e.target.closest('button'), item = e.target.closest('article.item');
    if (!button || !item) return;
    if (button.dataset.answer) return answer(item, button.dataset.answer);
    if (button.classList.contains('undo')) return undo(item);
    if (button.classList.contains('show')) return show(item);
    if (button.classList.contains('copy')) {
      await copy($('code', button.parentElement).textContent);
      button.classList.add('done');
      setTimeout(() => button.classList.remove('done'), 1200);
    } else if (button.classList.contains('choose')) {
      const on = button.getAttribute('aria-pressed') !== 'true';
      $$('button.choose', item).forEach(b => b.setAttribute('aria-pressed', 'false'));
      button.setAttribute('aria-pressed', String(on));
      say(item, '');
      keep(item);
      // To choose is the answer to a question, unless something is being written with it.
      if (on && item.classList.contains('question') && !box(item).value.trim()) answer(item, 'choice');
    } else if (button.classList.contains('unpaste')) {
      button.parentElement.remove();
      keep(item);
    }
  });

  document.addEventListener('input', e => {
    const item = e.target.closest?.('article.item');
    if (!item || e.target !== box(item)) return;
    grow(e.target);
    say(item, '');
    keep(item);
  });
  // Enter sends an answer, Shift+Enter begins a new line; a review needs its button.
  document.addEventListener('keydown', e => {
    const item = e.target.closest?.('article.item.question');
    if (!item || e.target !== box(item) || e.key !== 'Enter' || e.shiftKey || e.isComposing) return;
    e.preventDefault();
    answer(item, chosen(item) ? 'choice' : 'own');
  });

  document.addEventListener('paste', async e => {
    const item = e.target.closest?.('article.item');
    const file = item && e.target === box(item) && [...e.clipboardData.files].find(f => /^image\/(png|jpeg)$/.test(f.type));
    if (!file) return;
    e.preventDefault();
    say(item, 'Adding the picture');
    try {
      const res = await fetch(`/api/answer/${item.dataset.id}/pictures/${item.dataset.round}`, { method: 'POST', headers: { 'Content-Type': file.type }, body: file });
      const text = await res.text();
      if (!res.ok) throw new Error(text);
      thumb(item, text);
      keep(item);
      say(item, '');
    } catch (err) { say(item, 'The picture was not added: ' + err.message); }
  });

  // --- what is new ---
  let version = null, looking = null;
  async function look(now) {
    if (looking) { await looking; if (!now) return; }
    return looking = (async () => {
      try {
        const is = await (await fetch('/api/live')).text();
        const old = version !== null && version !== is;
        if (now || old || waitsLong()) {
          const page = new DOMParser().parseFromString(await (await fetch(location.pathname)).text(), 'text/html');
          // The site is of another version: its new pages need its new scripts, so all is read again once nothing is lost by it.
          const made = page.documentElement.dataset.made;
          if (made && made !== document.documentElement.dataset.made) { if (free()) location.reload(); return; }
          merge(page);
        }
        version = is;
      } catch { /* the site is being swapped: the next look finds it */ }
    })().finally(() => looking = null);
  }
  // Typed words outlive a reload, but not the cursor in them, nor an item that is there no more.
  const free = () => !(document.hasFocus() && document.activeElement?.matches('textarea, input')) && !$('#large[open]')
    && !$$('video, audio').some(m => !m.paused) && !cards().some(i => i._sending || i._gone || i._next);
  // "Going to ..." becomes "Kept until ..." with time alone.
  let looked = Date.now();
  const waitsLong = () => { if (!$('article.answered') || Date.now() - looked < 15000) return false; looked = Date.now(); return true; };

  // --- nothing is pulled away from under the user ---
  // What it shows, without what they put in it.
  const looks = item => item.textContent + $$('img, video, audio', item).map(m => m.getAttribute('src')).join();
  const busy = item => !!box(item) && !item._done && (item._sending || begun(item) || box(item) === document.activeElement);
  const read = item => { const r = item.getBoundingClientRect(); return !!box(item) && !item._done && isOpen(item) && r.bottom > 0 && r.top < innerHeight; };
  // Below the box, where it moves nothing.
  function notice(item, html) {
    if (!$('.notice', item)) $('.answer', item).insertAdjacentHTML('beforeend', '<span class="notice"></span>');
    $('.notice', item).innerHTML = html;
  }
  // Asked no more: it stays, says so, and still sends. It goes when they come back to the page and have nothing in it.
  async function close(item) {
    if (item._gone) return;
    item._gone = true;
    item.classList.remove('waits');
    try { notice(item, await (await fetch('/api/closed/' + item.dataset.id)).text()); } catch { item._gone = false; }
  }
  // Another wording or round: they see it when they say so, with what they typed.
  function changed(item, next) {
    if (item.dataset.round === next.dataset.round && item._looks === looks(next)) { item.dataset.key = next.dataset.key; return; }
    item._next = next;
    item._gone = false;
    item.classList.add('waits');
    notice(item, 'An agent changed this. <button type="button" class="show">Show it</button>');
  }
  function show(item) {
    const put = document.importNode(item._next, true);
    if (begun(item)) localStorage.setItem(kept(put), JSON.stringify({ text: box(item).value, chosen: chosen(item), mine: mine(item) }));
    if (kept(put) !== kept(item)) localStorage.removeItem(kept(item));
    item.replaceWith(put);
    ready(put);
    $('details.fold', put).open = true;
    grow(box(put));
    box(put).focus();
  }

  function renew(list, there) {
    const ids = new Set(there.map(i => i.id));
    cards(list).filter(i => !ids.has(i.id) && !i._gone).forEach(i => busy(i) || read(i) ? close(i) : i.remove());
    there.forEach((next, n) => {
      const item = document.getElementById(next.id);
      if (item) {
        if (item.dataset.key === next.dataset.key || item._sending && !item._done) return;
        if (busy(item) && box(next)) return changed(item, next);
        const put = document.importNode(next, true);
        const open = isOpen(item) && !put.matches('.answered, .read');
        item.replaceWith(put);
        $('details.fold', put).open = open;
        ready(put);
        return;
      }
      // A new one stands before the next that is here already: no other is moved.
      const put = document.importNode(next, true);
      const after = there.slice(n + 1).map(i => document.getElementById(i.id)).find(i => i && list.contains(i));
      // It opens by itself only when nothing else is open.
      if (cards(list).some(i => fresh(i) && isOpen(i))) $('details.fold', put).open = false;
      list.insertBefore(put, after ?? null);
      ready(put);
    });
  }

  function merge(page) {
    for (const id of ['nav-for-you', 'nav-for-agents']) {
      const [here, there] = [document.getElementById(id), page.getElementById(id)];
      if (here && there && here.innerHTML !== there.innerHTML) { here.innerHTML = there.innerHTML; here.dataset.count = there.dataset.count; }
    }
    const [count, now] = [$('a.todocount'), $('a.todocount', page)];
    if (count && now) { count.textContent = now.textContent; count.className = now.className; }
    // What the user looks at stays where it is on the screen, whatever comes in above it.
    const seen = cards().find(i => i.contains(document.activeElement)) ?? cards().find(i => i.getBoundingClientRect().bottom > 80);
    const top = scrollY > 0 ? seen?.getBoundingClientRect().top : undefined;
    for (const sel of ['.asked', '.inbox']) {
      const [list, other] = [$(sel), $(sel, page)];
      if (list && other) renew(list, cards(other));
    }
    // A long one that folded when it was answered: its line comes into sight, not what is far below it.
    const still = seen && document.getElementById(seen.id);
    if (top !== undefined && still) scrollBy({ top: still.getBoundingClientRect().top - (still === seen ? top : Math.max(top, 80)), behavior: 'instant' });
    title();
  }
  const name = document.title;
  function title() {
    const n = +($('#nav-for-you')?.dataset.count ?? 0);
    document.title = (n && location.pathname === '/for-you' ? `(${n}) ` : '') + name;
  }

  function ages() {
    for (const a of $$('.age[data-time]')) {
      const min = (Date.now() - a.dataset.time) / 60000, days = Math.floor(min / 1440);
      a.textContent = min < 1 ? 'just now' : min < 60 ? `${Math.floor(min)} min ago` : min < 1440 ? `${Math.floor(min / 60)} h ago` : days === 1 ? 'yesterday' : `${days} days ago`;
    }
  }
  setInterval(ages, 30000);
  setInterval(() => { if (!document.hidden) look(); }, 3000);
  document.addEventListener('visibilitychange', () => {
    if (document.hidden) return;
    cards().filter(i => i._gone && !busy(i)).forEach(i => i.remove());
    look();
  });

  cards().forEach(ready);
  title();
  look();
})();
