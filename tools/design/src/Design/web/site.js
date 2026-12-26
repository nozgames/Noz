// A list (table.sortable) sorts by a column when its name is clicked: up, down, then as it was. A
// cell with data-sort (a thing's name) sorts by that, the others by what they show.
// A list's row opens its page. A picture opens over the page. What scrolls sideways shows on which side there is more.
// A sound (button.play) plays, one at a time.
(() => {
  // --- sorting the lists ---
  const sortValue = td => {
    if (td && td.dataset.sort !== undefined) return { num: null, text: td.dataset.sort.toLowerCase() };
    const text = (td ? td.innerText : '').trim();
    const m = text.match(/-?\d+(\.\d+)?/);
    return { num: m ? parseFloat(m[0]) : null, text: text.toLowerCase() };
  };
  function sortBy(table, th) {
    const col = th.cellIndex;
    const tbody = table.tBodies[0];
    if (!table._order) table._order = Array.from(tbody.rows);
    const state = th.dataset.sort === 'up' ? 'down' : th.dataset.sort === 'down' ? '' : 'up';
    table.querySelectorAll('th').forEach(h => delete h.dataset.sort);
    let rows = table._order.slice();
    const head = rows.shift();
    if (state) {
      const data = rows.filter(r => !r.classList.contains('group'));
      data.sort((a, b) => {
        const x = sortValue(a.cells[col]), y = sortValue(b.cells[col]);
        let d;
        if (x.num !== null && y.num !== null) d = x.num - y.num;
        else if (x.num !== null) d = -1;
        else if (y.num !== null) d = 1;
        else d = x.text.localeCompare(y.text);
        return state === 'up' ? d : -d;
      });
      rows = data;
      th.dataset.sort = state;
      table.classList.add('sorted');
    } else table.classList.remove('sorted');
    tbody.appendChild(head);
    rows.forEach(r => tbody.appendChild(r));
    table.querySelectorAll('tr.group').forEach(g => g.style.display = state ? 'none' : '');
  }

  document.addEventListener('click', e => {
    const th = e.target.closest('table.sortable th:not(.mark)');
    if (th) { sortBy(th.closest('table'), th); return; }
    if (e.target.closest('a, summary, button, textarea, input, video, audio')) return;
    const row = e.target.closest('table.list tr');
    const link = row && row.querySelector('a[href]');
    if (link) location.href = link.href;
  });

  // --- a picture (a.zoom), large, over the page ---
  // The X, a click beside it or, with a mouse, on it, Esc and Back close it: open, it is a step of its own in the
  // history. The arrows and a swipe go through those that stand together; two fingers enlarge it.
  let large = null, all = [], at = 0, scale = 1, x = 0, y = 0, pinched = false;
  const fingers = new Map();
  const img = () => large.querySelector('img');
  const place = () => { img().style.transform = `translate(${x}px, ${y}px) scale(${scale})`; };
  function show(n) {
    at = (n + all.length) % all.length;
    [scale, x, y] = [1, 0, 0];
    img().src = all[at].src;
    img().alt = large.querySelector('p').textContent = all[at].alt;
    place();
  }
  const middle = () => { const f = [...fingers.values()]; return { x: f.reduce((s, p) => s + p.x, 0) / f.length, y: f.reduce((s, p) => s + p.y, 0) / f.length, apart: f.length > 1 ? Math.hypot(f[0].x - f[1].x, f[0].y - f[1].y) : 0 }; };
  function make() {
    large = document.createElement('dialog');
    large.id = 'large';
    large.innerHTML = '<div><img draggable="false"><p></p></div><footer><button type="button" aria-label="Previous">&lsaquo;</button><button type="button" aria-label="Close" autofocus>&times;</button><button type="button" aria-label="Next">&rsaquo;</button></footer>';
    document.body.append(large);
    const [before, , next] = large.querySelectorAll('button');
    large.addEventListener('click', e => {
      if (e.target === before) show(at - 1);
      else if (e.target === next) show(at + 1);
      else if (e.target !== img() || e.pointerType === 'mouse') large.close();
    });
    large.addEventListener('keydown', e => {
      if (/^Arrow(Left|Right)$/.test(e.key)) { e.preventDefault(); show(at + (e.key === 'ArrowRight' ? 1 : -1)); }
    });
    large.addEventListener('close', settle);
    const stage = large.querySelector('div');
    stage.addEventListener('pointerdown', e => {
      if (e.pointerType === 'mouse') return;
      fingers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      pinched = fingers.size > 1;
    });
    stage.addEventListener('pointermove', e => {
      if (!fingers.has(e.pointerId)) return;
      const was = middle();
      fingers.set(e.pointerId, { x: e.clientX, y: e.clientY });
      const is = middle(), to = is.apart ? Math.min(8, Math.max(1, scale * is.apart / was.apart)) : scale;
      // What is between the fingers stays between them.
      const cx = img().offsetLeft + img().offsetWidth / 2, cy = img().offsetTop + img().offsetHeight / 2;
      x = is.x - cx - (was.x - cx - x) * to / scale;
      y = scale === 1 && to === 1 ? 0 : is.y - cy - (was.y - cy - y) * to / scale;
      scale = to;
      place();
    });
    for (const end of ['pointerup', 'pointercancel']) stage.addEventListener(end, e => {
      if (!fingers.delete(e.pointerId) || fingers.size) return;
      if (scale > 1) {
        // It cannot be lost beside the screen.
        const [w, h] = [img().offsetWidth * scale / 2, img().offsetHeight * scale / 2];
        [x, y] = [Math.max(-w, Math.min(w, x)), Math.max(-h, Math.min(h, y))];
        return place();
      }
      const swiped = end === 'pointerup' && !pinched && all.length > 1 && Math.abs(x) > 50 ? -Math.sign(x) : 0;
      show(at + swiped);
    });
  }
  // Closed, its step in the history goes too (also after a reload, or forward to it).
  const settle = () => { if (history.state?.picture && !large?.open) history.back(); };
  addEventListener('popstate', () => { if (large?.open && !history.state?.picture) large.close(); else settle(); });
  settle();
  document.addEventListener('click', e => {
    const a = e.target.closest('a.zoom');
    if (!a || e.ctrlKey || e.shiftKey || e.metaKey) return;
    e.preventDefault();
    if (!large) make();
    const near = l => l.closest('article.item, .pictures'), links = [...document.querySelectorAll('a.zoom')].filter(l => near(l) === near(a));
    all = links.map(l => ({ src: l.href, alt: l.querySelector('img').alt }));
    fingers.clear();
    large.classList.toggle('one', all.length === 1);
    show(links.indexOf(a));
    large.showModal();
    history.pushState({ picture: true }, '');
  });

  // --- a sound among the words (button.play) ---
  // A click plays it from its start, another stops it. Left and right go to the one beside it, and play it. Its file is
  // read when it is first played, with those beside it: to change from one to the other takes no time.
  const line = b => [...(b.closest('tr, li, p') ?? b.parentElement).querySelectorAll('button.play')];
  const media = b => {
    let a = b.parentElement.querySelector('audio');
    if (a) return a;
    a = document.createElement('audio');
    a.preload = 'auto';
    a.src = b.dataset.src;
    const shows = on => { b.classList.toggle('on', on); b.setAttribute('aria-label', (on ? 'Stop ' : 'Play ') + b.dataset.name); if (!on) b.querySelector('i').style.width = ''; };
    const moves = () => { if (a.paused) return; b.querySelector('i').style.width = 100 * a.currentTime / (a.duration || Infinity) + '%'; requestAnimationFrame(moves); };
    a.addEventListener('play', () => { shows(true); moves(); });
    a.addEventListener('pause', () => shows(false));
    a.addEventListener('error', () => { shows(false); b.disabled = true; b.title = "This browser can't play it"; });
    b.after(a);
    return a;
  };
  const play = b => {
    const a = media(b);
    a.currentTime = 0;
    a.play().catch(() => {});
    line(b).forEach(media);
  };
  document.addEventListener('click', e => {
    const b = e.target.closest('button.play');
    if (!b || b.disabled) return;
    e.preventDefault();
    if (b.classList.contains('on')) media(b).pause(); else play(b);
  });
  document.addEventListener('keydown', e => {
    const by = { ArrowLeft: -1, ArrowRight: 1 }[e.key];
    if (!by || e.ctrlKey || e.altKey || e.metaKey || e.shiftKey || !e.target.matches('button.play')) return;
    const all = line(e.target).filter(b => !b.disabled), to = all[(all.indexOf(e.target) + by + all.length) % all.length];
    if (all.length < 2) return;
    e.preventDefault();
    to.focus();
    play(to);
  });
  // What begins to be heard stops the sound before it, a review's too; two films may run beside each other.
  document.addEventListener('play', e => {
    if (e.target.muted) return;
    document.querySelectorAll('audio, video').forEach(m => { if (m !== e.target && !m.paused && !m.muted && (m.matches('audio') || e.target.matches('audio'))) m.pause(); });
  }, true);

  // --- what is wider than its place ---
  const wide = 'main table, main pre.code, main figure.drawing';
  const more = e => {
    const scrolls = getComputedStyle(e).overflowX === 'auto', rest = e.scrollWidth - e.clientWidth - e.scrollLeft;
    e.classList.toggle('moreleft', scrolls && e.scrollLeft > 2);
    e.classList.toggle('moreright', scrolls && rest > 2);
  };
  const sizes = new ResizeObserver(all => all.forEach(a => more(a.target)));
  document.querySelectorAll(wide).forEach(e => sizes.observe(e));
  document.addEventListener('scroll', e => { if (e.target.matches?.(wide)) more(e.target); }, { capture: true, passive: true });
})();
