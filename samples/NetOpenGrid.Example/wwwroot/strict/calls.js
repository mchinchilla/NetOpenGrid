/* Host bar of Pages/Calls.cshtml. It only listens: the grid raises netgrid:state on its root (the event bubbles up to
   document) each time its state changes and it rewrites the address bar: a filter from a header, a chip removed, a
   search, a sort, another page or page size. The first render raises nothing; the page renders the bar from the URL.

   detail = { grid, query, filters, q, sort, page, pageSize, cursor, groupBy }
     query    the grid's own query as it now stands in the URL, without this page's own parameters
     filters  [{ field, op, value, values? }]   (values: the elements of an "in" filter) */
document.addEventListener('netgrid:state', (e) => {
  const bar = document.querySelector('[data-calls-bar]');
  if (!bar || e.detail.grid !== 'calls') return;

  const { query, filters, q, sort } = e.detail;
  const parts = [filters.length === 0 ? 'No filters' : `Filtered by ${filters.map((f) => f.field).join(', ')}`];
  if (q) parts.push(`search "${q}"`);
  if (sort.length > 0) parts.push(`sorted by ${sort.map((s) => `${s.field} ${s.dir}`).join(', ')}`);
  bar.querySelector('[data-calls-summary]').textContent = parts.join(' · ');

  const changes = bar.querySelector('[data-calls-changes]');
  changes.textContent = String(Number(changes.textContent) + 1);

  // Whatever depends on the grid's filters is asked for with the same query: here, the export of this view.
  bar.querySelector('[data-calls-export]').href = `${bar.dataset.exportBase}${query ? '?' + query : ''}`;
});
