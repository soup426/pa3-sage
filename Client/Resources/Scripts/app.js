import { renderChat } from './pages/chat.js?v=20260414-2';
import { api } from './api.js?v=20260414-1';

function getAppRoot() {
  return document.getElementById('app');
}

function navigate() {
  const raw = window.location.hash.slice(1) || 'chat';
  const [route] = raw.split('?');
  if (route === 'chat') renderChat(getAppRoot());
  else renderChat(getAppRoot());
}

window.addEventListener('hashchange', navigate);
navigate();

async function updateStatusPill() {
  const pill = document.getElementById('status-pill');
  if (!pill) return;
  try {
    const t0 = performance.now();
    await api.getHealth();
    const ms = Math.round(performance.now() - t0);
    pill.innerHTML = `<span class="status-dot ok"></span><span>API</span><span class="text-white-50">${ms}ms</span>`;
  } catch {
    pill.innerHTML = `<span class="status-dot down"></span><span>API</span><span class="text-white-50">down</span>`;
  }
}

updateStatusPill();
setInterval(updateStatusPill, 5000);

