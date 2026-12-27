// The page only receives validated {method, args} data from its launch process.
(async () => {
  const report = () => fetch('blocked', { method: 'POST' }).catch(() => {});
  window.addEventListener('securitypolicyviolation', report);
  window.addEventListener('error', report);
  window.addEventListener('unhandledrejection', report);
  try {
    let result = navigator.userAgent;
    for (let id = 0; ; id++) {
      const response = await fetch('step', { method: 'POST',
        headers: { 'Content-Type': 'application/json' }, body: JSON.stringify([id, result]) });
      if (response.status === 204) return;
      if (!response.ok) throw new Error('Relay stopped');
      const { method, args } = await response.json();
      if (method === 'ready') result = !!window.courseware && typeof window.courseware.open === 'function';
      else {
        if (!Object.hasOwn(window.courseware, method)) throw new Error('Unknown method');
        result = window.courseware[method](...args);
      }
    }
  } catch { await report(); }
})();
