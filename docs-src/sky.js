// The sky at the top of each page follows the housing lottery, as it does in the plugin: day while entries are open,
// night while results are out, with the sun or the moon as far along its arc as the period is.
// build.py puts this in every page's head, so the right sky is there before anything is drawn, and fills in the
// lottery's days from the plugin's own code. It asks nothing of any server.
(function (root, opened, entries, results) {
  var day = 864e5, cycle = (entries + results) * day;
  var into = ((Date.now() - opened) % cycle + cycle) % cycle, night = into >= entries * day;
  root.dataset.sky = night ? 'night' : 'day';
  root.dataset.ends = Date.now() - into + (night ? cycle : entries * day);
  root.style.setProperty('--t', ((night ? into - entries * day : into) / ((night ? results : entries) * day)).toFixed(4));
  if (night) document.querySelector('meta[name=theme-color]').content = '#071a32';
})(document.documentElement, OPENED, ENTRIES, RESULTS);
