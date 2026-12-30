// Caretaker on the website. He moves as he does in the plugin: each move is a sheet of small pictures of his 3D model, drawn
// one after the other, and starts and ends as he rests, so any can follow any. A sheet is only fetched once it's needed.
// Pick a question and he answers. Nothing is sent anywhere.
var ctStill = matchMedia('(prefers-reduced-motion: reduce)').matches, ctMoves;
// Brings the picture in `box` to life. Gives back play(moves, then): plays them in a row, and idles afterwards.
function caretaker(box) {
  var img = box.querySelector('img'), art = img.src.replace(/[^\/]+$/, ''), canvas = document.createElement('canvas'), ink = canvas.getContext('2d');
  var row = [], now = null, sheets = {}, moves = null, seen = false, asked = false, gap = 0, idles = 0;
  ctMoves = ctMoves || fetch(art + 'moves.json').then(function (r) { return r.json(); });
  var sheet = function (name) {
    if (!sheets[name]) { var s = sheets[name] = new Image(); s.src = art + 'move-' + name + '.webp'; s.decode().then(function () { s.ready = true; }, function () { s.failed = true; }); }
    return sheets[name];
  };
  var tick = function (time) {
    if (!seen) { asked = false; return; }
    requestAnimationFrame(tick);
    if (!now) {
      if (!row.length) {
        if (box.dataset.loop) row.push({ name: box.dataset.loop });
        else if (!gap) { gap = time + 1300 + Math.random() * 1900; return; } else if (time < gap) return; else row.push({ name: ++idles % 3 ? 'blink' : 'glance' });
      }
      gap = 0;
      var s = sheet(row[0].name);
      if (s.failed) { var missed = row.shift(); if (missed.start) missed.start(); return; }
      if (!s.ready) return;
      now = row.shift(); now.from = time; now.shown = -1;
      if (now.start) now.start();
    }
    var m = moves.clips[now.name], order = m.order, count = order ? order.length : m.frames, f = Math.floor((time - now.from) * moves.fps / 1000);
    if (f >= count) { now = null; if (row.length || box.dataset.loop) return; ink.clearRect(0, 0, canvas.width, canvas.height); img.style.opacity = 1; canvas.hidden = true; return; }
    draw(m, order ? order[f] : f, f);
  };
  var draw = function (m, frame, f) {
    if (now.shown === f) return;
    now.shown = f; canvas.hidden = false; img.style.opacity = 0;
    ink.clearRect(0, 0, canvas.width, canvas.height);
    ink.drawImage(sheets[now.name], frame % m.across * m.cell[0], Math.floor(frame / m.across) * m.cell[1], m.cell[0], m.cell[1], m.x, m.y, m.w, m.h);
  };
  var him = {
    play: function (list) { list.forEach(function (l) { sheet(l.name); }); row = list; now = null; gap = 0; }
  };
  ctMoves.then(function (all) {
    moves = all; canvas.width = canvas.height = all.size; canvas.hidden = true; canvas.setAttribute('aria-hidden', 'true'); box.append(canvas);
    var first = true;
    new IntersectionObserver(function (e) {
      seen = e[e.length - 1].isIntersecting;
      if (!seen) return;
      if (first && box.dataset.first && !row.length) { img.style.opacity = 0; var s = sheet(box.dataset.first); him.play([{ name: box.dataset.first }]); s.decode().catch(function () { img.style.opacity = 1; }); }
      first = false;
      if (!asked) { asked = true; requestAnimationFrame(tick); }
    }, { threshold: .35 }).observe(box);
  }, function () { });
  return him;
}
document.querySelectorAll('.ct-him').forEach(function (box) { if (!ctStill) box.him = caretaker(box); });

document.querySelectorAll('.ct').forEach(function (box) {
  var him = box.querySelector('.ct-him').him, says = box.querySelectorAll('.ct-say'), asks = box.querySelectorAll('[data-say]'), timers = [];
  var later = function (what, ms) { timers.push(setTimeout(what, ms)); };
  // Each word keeps its place from the start, so nothing jumps while he speaks.
  var words = function (p) {
    if (!p.dataset.cut) {
      p.dataset.cut = 1;
      var walk = document.createTreeWalker(p, NodeFilter.SHOW_TEXT), texts = [];
      while (walk.nextNode()) texts.push(walk.currentNode);
      texts.forEach(function (text) {
        var parts = document.createDocumentFragment();
        text.data.split(/(\s+)/).forEach(function (w) { if (w.trim()) { var s = document.createElement('span'); s.className = 'w'; s.textContent = w; parts.append(s); } else parts.append(w); });
        text.replaceWith(parts);
      });
    }
    return p.querySelectorAll('.w');
  };
  var speak = function (say, end) {
    timers.forEach(clearTimeout); timers = [];
    if (!him) return;
    var all = words(say.querySelector('.ct-words')), after = say.querySelector('.ct-after'), loops = Math.max(1, Math.round(all.length * .085 / 1.35)), pace = (loops * 1350 + 300) / all.length;
    all.forEach(function (w) { w.style.opacity = 0; });
    if (after) after.style.opacity = 0;
    var begun = false, begin = function () {
      if (begun) return;
      begun = true;
      all.forEach(function (w, i) { later(function () { w.style.opacity = 1; }, i * pace); });
      later(function () { if (after) after.style.opacity = 1; }, all.length * pace);
    };
    var row = [{ name: 'think' }, { name: 'talkin', start: begin }];
    for (var i = 0; i < loops; i++) row.push({ name: 'talk' });
    row.push({ name: 'talkout' });
    if (end) row.push({ name: end });
    him.play(row);
    later(begin, 2600);  // his words don't wait for a slow connection
  };
  var show = function (id) {
    says.forEach(function (s) { s.hidden = s.id !== id; });
    var say = document.getElementById(id);
    speak(say, say.dataset.end);
  };
  asks.forEach(function (ask) {
    ask.addEventListener('click', function () {
      if (ask.closest('.ct-asks')) asks.forEach(function (a) { a.setAttribute('aria-pressed', a === ask); });
      show(ask.dataset.say);
    });
  });
  // The kinds of questions, one row of them at a time.
  var tabs = box.querySelectorAll('[data-kind]');
  tabs.forEach(function (tab) {
    tab.addEventListener('click', function () {
      tabs.forEach(function (t) { t.setAttribute('aria-pressed', t === tab); });
      box.querySelectorAll('.ct-asks').forEach(function (row) { row.hidden = row.id !== tab.dataset.kind; });
      document.querySelector('#' + tab.dataset.kind + ' [data-say]').click();
    });
  });
});
document.querySelectorAll('.ct-size input').forEach(function (range) {
  var box = range.closest('.ct-size'), him = box.querySelector('img'), line = box.querySelector('output'), was = +range.value;
  range.addEventListener('input', function () {
    var now = +range.value;
    box.style.setProperty('--size', now / 100);
    line.textContent = now >= +range.max ? 'This is as large as I get. Any more, and I\u2019d need planning permission.'
      : now <= +range.min ? 'This is as small as I get. Any less, and you\u2019d lose me in the carpet.'
      : now === 100 ? 'Back to my usual size. One can\u2019t improve on a classic.'
      : now > was ? 'Larger it is. Do mind the ceiling.' : now < was ? 'Smaller it is. More room for the furniture.' : line.textContent;
    him.src = him.src.replace(/[^\/]+$/, now >= +range.max ? 'glad.webp' : 'rest.webp');
    was = now;
  });
});
