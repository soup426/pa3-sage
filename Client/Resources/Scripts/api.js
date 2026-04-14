function computeApiBaseUrl() {
  const { hostname, port } = window.location;

  // Local dev: frontend on :3999, API on :5032
  if (hostname === 'localhost' || hostname === '127.0.0.1') return 'http://localhost:5032/api';

  // Non-local: always use same-origin routing via the reverse proxy (Caddy / tunnel).
  // Avoids CORS issues and keeps API private (no direct :5032 browser calls).
  return '/api';
}

const API_BASE_URL = computeApiBaseUrl();

async function request(path, { method = 'GET', body } = {}) {
  const res = await fetch(`${API_BASE_URL}${path}`, {
    method,
    headers: (() => {
      const h = {};
      const key = localStorage.getItem('pa3_api_key');
      if (key) h['X-PA3-API-Key'] = key;
      if (body) h['Content-Type'] = 'application/json';
      return Object.keys(h).length ? h : undefined;
    })(),
    body: body ? JSON.stringify(body) : undefined,
  });

  const text = await res.text();
  let json = null;
  if (text) {
    try { json = JSON.parse(text); } catch { json = { raw: text }; }
  }

  if (!res.ok) {
    const msg = json?.error?.message || json?.message || res.statusText || 'Request failed';
    throw new Error(msg);
  }
  return json;
}

export const api = {
  getHealth: () => request('/health'),
  chat: (payload) => request('/chat', { method: 'POST', body: payload }),
  listAnthropicModels: () => request('/anthropic/models'),
  listOllamaModels: () => request('/ollama/models'),
};

