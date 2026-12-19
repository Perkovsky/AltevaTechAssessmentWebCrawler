// Minimal "router": the links of each view exist only after this script ran and an API call returned.
const routes = {
  '/spa/': ['/spa/products.html', '/spa/about.html', 'https://external.example.org/'],
  '/spa/products.html': ['/spa/item-1.html', '/spa/'],
  '/spa/about.html': ['/spa/'],
  '/spa/item-1.html': ['/spa/products.html'],
};

(async () => {
  await fetch('/api/data');                          // the network-idle wait must cover this
  await new Promise(resolve => setTimeout(resolve, 300)); // and the DOM-settle wait this
  const root = document.getElementById('root');
  const nav = document.createElement('nav');
  for (const href of routes[location.pathname] ?? []) {
    const a = document.createElement('a');
    a.href = href;
    a.textContent = href;
    nav.appendChild(a);
  }
  root.replaceChildren(nav);
  document.title = 'SPA ' + location.pathname;
})();
