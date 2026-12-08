/* Host script of Pages/Multi.cshtml: the page's own tabs, a button, and a line that shows what the grids announce.
   Nothing here reaches into a grid: the page shows and hides its own elements and sends or hears events. */

// Tabs. Showing a panel is all it takes: a deferred grid asks for its rows when it comes on screen.
const tabs = Array.from(document.querySelectorAll('[role="tab"]'));
const show = (tab) => {
  for (const other of tabs) {
    const on = other === tab;
    other.setAttribute('aria-selected', String(on));
    other.tabIndex = on ? 0 : -1;
    document.getElementById(other.getAttribute('aria-controls')).hidden = !on;
  }
};
for (const tab of tabs) {
  tab.addEventListener('click', () => show(tab));
  tab.addEventListener('keydown', (e) => {
    if (e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') return;
    const next = tabs[(tabs.indexOf(tab) + (e.key === 'ArrowRight' ? 1 : tabs.length - 1)) % tabs.length];
    show(next);
    next.focus();
  });
}

// A host that would rather not wait for the user: netgrid:activate makes a deferred grid load now.
// Without "grid" it is for every grid of the page; { grid: 'top-cities' } would be for that one.
document.querySelector('[data-multi-activate]').addEventListener('click', () => {
  document.dispatchEvent(new CustomEvent('netgrid:activate', { detail: {} }));
});

// What the grids tell the page. Both events bubble from the grid's root up to document.
//   netgrid:state   { grid, urlPrefix, query, filters, q, sort, … }   urlPrefix: the grid's prefix in the address, or null
//   netgrid:detail  { grid, url, key, open }                          the row of a master that was opened or closed
const log = document.querySelector('[data-multi-log]');
document.addEventListener('netgrid:state', (e) => {
  const { grid, urlPrefix, query } = e.detail;
  log.textContent = `${grid} changed (${urlPrefix ? `under "${urlPrefix}."` : 'plain parameters'}): ${query || 'no parameters'}`;
});
document.addEventListener('netgrid:detail', (e) => {
  const { grid, key, open } = e.detail;
  log.textContent = `${grid} ${open ? 'opened' : 'closed'} the detail of ${key}`;
});
