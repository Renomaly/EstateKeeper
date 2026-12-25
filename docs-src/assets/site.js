// EstateKeeper website: the lottery's time left, copy buttons, the phone menu and larger pictures. No tracking.
var root = document.documentElement, now = document.querySelector('.now');
if (now && root.dataset.ends) {
  var tell = function () {
    var ends = new Date(+root.dataset.ends), minutes = Math.max(0, Math.floor((ends - Date.now()) / 6e4));
    var days = Math.floor(minutes / 1440), hours = Math.floor(minutes / 60) % 24;
    now.querySelector('b').textContent = days ? days + 'd ' + hours + 'h' : hours ? hours + 'h ' + minutes % 60 + 'm' : minutes + 'm';
    now.querySelector('span').textContent = (root.dataset.sky === 'night' ? 'until entries open, ' : 'until entries close, ') +
      ends.toLocaleDateString(undefined, { weekday: 'short', day: 'numeric', month: 'short' }) + ' at ' + ends.toLocaleTimeString(undefined, { hour: 'numeric', minute: '2-digit' });
  };
  tell(); now.hidden = false; setInterval(tell, 3e4);
}
document.querySelectorAll('[data-copy]').forEach(function (btn) {
  btn.addEventListener('click', function () {
    var from = document.getElementById(btn.dataset.copy);
    var say = function (text, ms) { btn.textContent = text; setTimeout(function () { btn.textContent = 'Copy'; }, ms); };
    var manual = function () { window.getSelection().selectAllChildren(from); say('Press Ctrl+C', 3000); };
    if (navigator.clipboard && window.isSecureContext) navigator.clipboard.writeText(from.textContent.trim()).then(function () { say('Copied ✓', 2000); }, manual);
    else manual();
  });
});
var menu = document.querySelector('.menu-btn');
if (menu) menu.addEventListener('click', function () {
  var open = document.getElementById(menu.getAttribute('aria-controls')).classList.toggle('open');
  menu.setAttribute('aria-expanded', open ? 'true' : 'false');
});
var zoom = document.querySelector('dialog.zoom');
if (zoom && zoom.showModal) {
  document.querySelectorAll('.zoom-link').forEach(function (link) {
    link.addEventListener('click', function (e) {
      // On a phone the picture opens on its own, where it can be pinched larger.
      if (e.ctrlKey || e.metaKey || e.shiftKey || innerWidth < 700) return;
      e.preventDefault();
      var large = zoom.querySelector('img');
      large.src = link.href; large.alt = link.querySelector('img').alt; large.style.borderRadius = link.parentNode.style.getPropertyValue('--round');
      zoom.showModal();
    });
  });
  zoom.addEventListener('click', function (e) { if (e.target === zoom || e.target.tagName === 'BUTTON') zoom.close(); });
}
