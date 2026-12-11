const cacheName = 'cfl-workbench-89';
const shell = ['/', '/workbench.css', '/workbench.js', '/lucide.min.js', '/app.webmanifest',
  '/favicon.ico', '/icon-192.png', '/icon-512.png', '/sdoc-assets/cfl-logo.jpg', '/pump-report.js', '/pdf-files.js',
  '/pump-batch.js', '/duty-units.js', '/mobile-offline.js', '/version-log.js', '/version-log.css', '/pump-model.css',
  '/pump-model-link.js', '/pump-model-viewer.js', '/pump-unit-plans.js', '/pump-models/dimension-references.json'];

self.addEventListener('install', event => {
  event.waitUntil(caches.open(cacheName).then(cache =>
    cache.addAll(shell.map(path => new Request(path, { cache: 'reload' })))));
});
self.addEventListener('activate', event => {
  event.waitUntil(caches.keys().then(keys => Promise.all(keys
    .filter(key => key.startsWith('cfl-workbench-') && key !== cacheName).map(key => caches.delete(key)))));
});
self.addEventListener('fetch', event => {
  const url = new URL(event.request.url);
  if (event.request.method !== 'GET' || url.origin !== location.origin || url.pathname.startsWith('/api/')) return;
  if (event.request.mode === 'navigate' && url.pathname === '/') {
    event.respondWith(fetch(event.request, { cache: 'no-cache' }).catch(() => caches.match('/')));
  } else if (shell.includes(url.pathname)) {
    event.respondWith(fetch(event.request, { cache: 'no-cache' }).catch(() => caches.match(url.pathname)));
  } else if (url.pathname.startsWith('/pump-models/') || url.pathname.startsWith('/vendor/pump-3d/') ||
      /^\/sdoc-assets\/vendor\/three\.(module|core)\.js$/.test(url.pathname)) {
    event.respondWith(caches.open(cacheName).then(async cache => {
      const mesh = url.pathname.endsWith('.glb');
      if (mesh) {
        const saved = await cache.match(event.request);
        if (saved) return saved;
      }
      try {
        const response = await fetch(event.request);
        if (response.ok) await cache.put(event.request, response.clone()).catch(() => {});
        return response;
      } catch {
        return await cache.match(event.request) ?? Response.error();
      }
    }));
  }
});
