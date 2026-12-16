// EstateKeeper website: copy buttons, the phone menu and screenshot zoom. No tracking.
document.querySelectorAll('[data-copy]').forEach(function (btn) {
  btn.addEventListener('click', function () {
    var text = document.getElementById(btn.dataset.copy).textContent.trim();
    var done = function () {
      btn.textContent = 'Copied ✓'; btn.classList.add('done');
      setTimeout(function () { btn.textContent = 'Copy'; btn.classList.remove('done'); }, 2000);
    };
    var manual = function () {
      window.getSelection().selectAllChildren(document.getElementById(btn.dataset.copy));
      btn.textContent = 'Press Ctrl+C';
      setTimeout(function () { btn.textContent = 'Copy'; }, 3000);
    };
    if (navigator.clipboard && window.isSecureContext) navigator.clipboard.writeText(text).then(done, manual); else manual();
  });
});
var menu = document.querySelector('.menu-btn');
if (menu) menu.addEventListener('click', function () {
  var nav = document.getElementById(menu.getAttribute('aria-controls'));
  var open = nav.classList.toggle('open');
  menu.setAttribute('aria-expanded', open ? 'true' : 'false');
});
var zoom = document.querySelector('dialog.zoom');
if (zoom && zoom.showModal) {
  document.querySelectorAll('.zoom-link').forEach(function (link) {
    link.addEventListener('click', function (e) {
      var img = link.querySelector('img');
      e.preventDefault();
      zoom.querySelector('img').src = img.currentSrc || img.src;
      zoom.querySelector('img').alt = img.alt;
      zoom.showModal();
    });
  });
  zoom.addEventListener('click', function (e) { if (e.target === zoom || e.target.tagName === 'BUTTON') zoom.close(); });
}
