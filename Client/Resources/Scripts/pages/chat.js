import { api } from '../api.js?v=20260414-1';

const AVAILABLE_CLASSES = [
  'MIS 321',
  'MIS 330',
  'MIS 460',
  'MIS 464',
  'GBA 246',
  'CySA+',
];

function el(tag, className, attrs = {}) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  for (const [k, v] of Object.entries(attrs)) node.setAttribute(k, v);
  return node;
}

function formatTime(d = new Date()) {
  // Simple, fast local time like 9:41 PM
  return d.toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' });
}

function escapeHtml(s) {
  return String(s)
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&#39;');
}

function renderMiniMarkdown(raw) {
  // Safe-ish minimal markdown renderer for our use-case:
  // - headings (#, ##, ###)
  // - bold (**text**)
  // - unordered lists (- item)
  // - paragraphs + line breaks
  const text = escapeHtml(raw ?? '');
  const lines = text.split('\n');
  let html = '';
  let inList = false;

  const closeList = () => {
    if (inList) {
      html += '</ul>';
      inList = false;
    }
  };

  for (const line of lines) {
    const l = line.trimEnd();
    if (!l.trim()) {
      closeList();
      html += '<div class="md-spacer"></div>';
      continue;
    }

    const h3 = l.match(/^###\s+(.*)$/);
    const h2 = l.match(/^##\s+(.*)$/);
    const h1 = l.match(/^#\s+(.*)$/);
    const li = l.match(/^\-\s+(.*)$/);

    if (h1 || h2 || h3) {
      closeList();
      const content = (h3?.[1] ?? h2?.[1] ?? h1?.[1] ?? '').trim();
      const cls = h1 ? 'md-h1' : h2 ? 'md-h2' : 'md-h3';
      html += `<div class="${cls}">${content}</div>`;
      continue;
    }

    if (li) {
      if (!inList) {
        html += '<ul class="md-ul">';
        inList = true;
      }
      html += `<li>${li[1].trim()}</li>`;
      continue;
    }

    closeList();
    html += `<div class="md-p">${l}</div>`;
  }

  closeList();
  // bold: run after structure; no nested markdown beyond this.
  html = html.replaceAll(/\*\*(.+?)\*\*/g, '<strong>$1</strong>');
  return html;
}

function appendMsg(log, role, content, metaText = null) {
  const row = el('div', `chat-row ${role}`);
  const bubble = el('div', 'chat-bubble');
  const meta = el('div', 'chat-meta');
  const roleLabel = role === 'assistant' ? 'Sage' : role === 'user' ? 'You' : role;
  meta.innerHTML = `${escapeHtml(metaText || roleLabel)} <span class="chat-time">• ${escapeHtml(formatTime())}</span>`;
  const msg = el('div', 'chat-msg');
  if (role === 'assistant') {
    msg.innerHTML = renderMiniMarkdown(content);
  } else {
    msg.textContent = content;
  }
  bubble.appendChild(meta);
  bubble.appendChild(msg);
  row.appendChild(bubble);
  log.appendChild(row);
  log.scrollTop = log.scrollHeight;
}

function appendTyping(log) {
  const row = el('div', 'chat-row assistant');
  row.dataset.typing = '1';
  const bubble = el('div', 'chat-bubble');
  const meta = el('div', 'chat-meta');
  meta.innerHTML = `Sage <span class="chat-time">• ${escapeHtml(formatTime())}</span>`;
  const msg = el('div', 'chat-msg');
  msg.innerHTML = `
    <div class="typing" aria-label="Sage is typing">
      <span class="dot"></span><span class="dot"></span><span class="dot"></span>
    </div>
  `;
  bubble.appendChild(meta);
  bubble.appendChild(msg);
  row.appendChild(bubble);
  log.appendChild(row);
  log.scrollTop = log.scrollHeight;
  return row;
}

function removeTyping(node) {
  if (node && node.parentNode) node.parentNode.removeChild(node);
}

function renderCitations(container, citations = []) {
  container.innerHTML = '';
  if (!citations.length) return;
  const list = el('div', '');
  container.appendChild(list);

  for (const c of citations) {
    const item = el('div', 'citation mb-2');
    const title = el('div', 'text-muted mono text-break');
    const label = c.sourceType === 'web'
      ? `web: ${c.title || (c.uri ? new URL(c.uri).hostname : 'site')}`
      : `notes: ${c.title || 'note'}`;
    title.textContent = label;

    const link = el('a', 'mono small text-break');
    link.target = '_blank';
    link.rel = 'noreferrer';
    link.href = c.uri || '#';
    link.textContent = c.uri || (c.path ? c.path.split('/').slice(-1)[0] : '');

    if (!c.uri) {
      link.removeAttribute('href');
      link.removeAttribute('target');
      link.removeAttribute('rel');
      link.className = 'mono small text-break text-muted';
    }
    item.appendChild(title);
    item.appendChild(link);
    list.appendChild(item);
  }
}

export function renderChat(root) {
  root.innerHTML = '';

  // Hosted mode UX: if we're not on localhost and we don't have an API key yet,
  // show a password gate first. This is just a UI wrapper around the API key auth.
  const hosted = !window.location.host.startsWith('localhost');
  const existingKey = (localStorage.getItem('pa3_api_key') || '').trim();
  if (hosted && !existingKey) {
    const wrap = el('div', 'auth-wrap');
    const gate = el('div', 'card shadow-sm auth-card');
    const body = el('div', 'card-body');
    body.innerHTML = `
      <div class="d-flex align-items-center gap-2 mb-2">
        <i class="bi bi-shield-lock"></i>
        <div class="fw-semibold">Unlock Sage</div>
      </div>
      <div class="text-muted small mb-3">Paste the password you were given to access the chat.</div>
      <div class="d-flex gap-2">
        <input class="form-control mono" id="gateKey" placeholder="Password">
        <button class="btn btn-primary" id="gateBtn" type="button">Unlock</button>
      </div>
      <div class="text-danger small mt-2 d-none" id="gateErr"></div>
    `;
    gate.appendChild(body);
    wrap.appendChild(gate);
    root.appendChild(wrap);

    const keyEl = body.querySelector('#gateKey');
    const btnEl = body.querySelector('#gateBtn');
    const errEl = body.querySelector('#gateErr');

    async function tryUnlock() {
      errEl.classList.add('d-none');
      const k = (keyEl.value || '').trim();
      if (!k) return;
      localStorage.setItem('pa3_api_key', k);
      try {
        await api.listOllamaModels(); // requires auth when hosted
        renderChat(root);
      } catch (e) {
        localStorage.removeItem('pa3_api_key');
        errEl.textContent = 'Invalid password.';
        errEl.classList.remove('d-none');
      }
    }

    btnEl.addEventListener('click', tryUnlock);
    keyEl.addEventListener('keydown', (e) => {
      if (e.key === 'Enter') tryUnlock();
    });
    keyEl.focus();
    return;
  }

  const howto = el('div', 'card shadow-sm');
  howto.innerHTML = `
    <div class="card-body">
      <div class="d-flex align-items-center justify-content-between gap-2 flex-wrap">
        <div>
          <div class="fw-semibold">How to use Sage</div>
          <div class="text-muted small">Ask a question, pick a model, and optionally include web sources.</div>
        </div>
        <button class="btn btn-sm btn-outline-secondary" type="button" id="howtoToggle">Hide</button>
      </div>
      <div class="mt-3" id="howtoBody">
        <div class="row g-2">
          <div class="col-12 col-lg-6">
            <div class="small text-muted mb-1">How it works</div>
            <div class="small">
              <div>- Your message is sent to the API, which calls the selected LLM (Ollama or Anthropic).</div>
              <div>- If <span class="fw-semibold">Include internet</span> is on, Sage fetches a few relevant pages and cites them.</div>
              <div>- Citations show the sources used for the answer.</div>
            </div>
          </div>
          <div class="col-12 col-lg-6">
            <div class="small text-muted mb-1">Examples</div>
            <div class="mono small">
              - <span class="text-body">Explain the Fetch API in 5 bullets. Cite sources.</span><br/>
              - <span class="text-body">Compare Mistral vs Qwen for coding.</span><br/>
              - <span class="text-body">Summarize this topic and give 3 key takeaways.</span>
            </div>
          </div>
        </div>
      </div>
    </div>
  `;
  root.appendChild(howto);

  const card = el('div', 'card shadow-sm chat-card');
  const body = el('div', 'card-body d-flex flex-column gap-3');
  root.appendChild(card);

  const controls = el('div', 'row g-2 align-items-end');

  const llmCol = el('div', 'col-6 col-lg-2');
  const llmLabel = el('label', 'form-label');
  llmLabel.textContent = 'LLM';
  const llmSelect = el('select', 'form-select');
  llmSelect.innerHTML = `
    <option value="ollama">Local (Ollama)</option>
    <option value="anthropic">Anthropic</option>
  `;
  llmCol.appendChild(llmLabel);
  llmCol.appendChild(llmSelect);

  const modelCol = el('div', 'col-6 col-lg-4');
  const modelLabel = el('label', 'form-label');
  modelLabel.textContent = 'Model';
  const modelSelect = el('select', 'form-select');
  modelCol.appendChild(modelLabel);
  modelCol.appendChild(modelSelect);

  const ragCol = el('div', 'col-6 col-lg-2');
  ragCol.innerHTML = `
    <label class="form-label">RAG</label>
    <div class="form-check">
      <input class="form-check-input" type="checkbox" id="useRag" checked>
      <label class="form-check-label" for="useRag">Use notes</label>
    </div>
    <div class="form-check">
      <input class="form-check-input" type="checkbox" id="useInternet">
      <label class="form-check-label" for="useInternet">Include internet</label>
    </div>
  `;

  const classesCol = el('div', 'col-12');
  const classesLabel = el('div', 'form-label mb-1');
  classesLabel.textContent = 'Available classes';
  const chipRow = el('div', 'chip-row');
  classesCol.appendChild(classesLabel);
  classesCol.appendChild(chipRow);

  const citeCol = el('div', 'col-12 col-lg-4');
  citeCol.innerHTML = `
    <label class="form-label">Output</label>
    <div class="form-check">
      <input class="form-check-input" type="checkbox" id="showCitations" checked>
      <label class="form-check-label" for="showCitations">Show citations</label>
    </div>
  `;

  controls.appendChild(llmCol);
  controls.appendChild(modelCol);
  controls.appendChild(ragCol);
  controls.appendChild(citeCol);
  controls.appendChild(classesCol);

  const settings = el('div', 'accordion mb-3');
  settings.innerHTML = `
    <div class="accordion-item">
      <h2 class="accordion-header">
        <button class="accordion-button collapsed" type="button" data-bs-toggle="collapse" data-bs-target="#settingsCollapse">
          Settings
        </button>
      </h2>
      <div id="settingsCollapse" class="accordion-collapse collapse">
        <div class="accordion-body" id="settingsBody"></div>
      </div>
    </div>
  `;
  settings.querySelector('#settingsBody').appendChild(controls);

  const log = el('div', 'chat-log border p-3');

  const form = el('form', 'd-flex gap-2 align-items-end');
  const input = el('textarea', 'form-control chat-input', { placeholder: 'Ask the all knowing Sage something...' });
  input.rows = 1;
  const send = el('button', 'btn btn-primary', { type: 'submit' });
  send.innerHTML = '<i class="bi bi-send"></i> Send';
  const clear = el('button', 'btn btn-outline-secondary', { type: 'button' });
  clear.innerHTML = '<i class="bi bi-trash3"></i> Clear';
  form.appendChild(input);
  form.appendChild(send);
  form.appendChild(clear);

  // Citations live BELOW the entire chat card as a Bootstrap accordion
  // so collapse/expand never affects the chat/input layout.
  const citationsWrap = el('div', 'accordion mt-3');
  citationsWrap.style.display = 'none';
  citationsWrap.innerHTML = `
    <div class="accordion-item">
      <h2 class="accordion-header">
        <button class="accordion-button collapsed" type="button" data-bs-toggle="collapse" data-bs-target="#citationsCollapse">
          Citations <span class="text-white-50 ms-2 mono small" id="citCount"></span>
        </button>
      </h2>
      <div id="citationsCollapse" class="accordion-collapse collapse">
        <div class="accordion-body" id="citationsBody"></div>
      </div>
    </div>
  `;
  const citationsBox = el('div', '');
  citationsWrap.querySelector('#citationsBody').appendChild(citationsBox);
  const setCitationCount = (n) => {
    const elCount = citationsWrap.querySelector('#citCount');
    if (elCount) elCount.textContent = n ? `(${n})` : '';
  };
  root.appendChild(citationsWrap);

  function autoGrow(t) {
    t.style.height = 'auto';
    t.style.height = `${Math.min(t.scrollHeight, 180)}px`;
  }

  input.addEventListener('input', () => autoGrow(input));
  input.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && !e.shiftKey) {
      e.preventDefault();
      form.requestSubmit();
    }
  });

  for (const cls of AVAILABLE_CLASSES) {
    const b = el('button', 'btn btn-sm btn-outline-secondary', { type: 'button' });
    b.textContent = cls;
    b.addEventListener('click', () => {
      const prefix = `${cls}: `;
      if (!input.value.trim().startsWith(prefix)) input.value = prefix;
      input.focus();
      autoGrow(input);
    });
    chipRow.appendChild(b);
  }

  clear.addEventListener('click', () => {
    log.innerHTML = '';
    citationsBox.textContent = '';
    citationsWrap.style.display = 'none';
    setCitationCount(0);
    appendMsg(log, 'assistant', 'Ready. Ask a question to start.');
    input.focus();
  });

  form.addEventListener('submit', async (e) => {
    e.preventDefault();
    const text = input.value.trim();
    if (!text) return;
    input.value = '';
    autoGrow(input);
    appendMsg(log, 'user', text);

    send.disabled = true;
    send.innerHTML = '<span class="spinner-border spinner-border-sm me-2" role="status" aria-hidden="true"></span>Sending';
    const typingNode = appendTyping(log);
    try {
      const payload = {
        message: text,
        llmProvider: llmSelect.value,
        llmModel: modelSelect.value || null,
        useRag: document.getElementById('useRag').checked,
        includeInternet: document.getElementById('useInternet').checked,
      };
      const res = await api.chat(payload);
      const meta = [
        'Sage',
        res.providerUsed || null,
        res.modelUsed || null,
        Number.isFinite(res.toolCallsUsed) ? `tools ${res.toolCallsUsed}` : null,
        Number.isFinite(res.latencyMs) ? `${(res.latencyMs / 1000).toFixed(1)}s` : null,
      ].filter(Boolean).join(' • ');
      removeTyping(typingNode);
      appendMsg(log, 'assistant', res.message || '(no response)', meta);
      const showCitations = document.getElementById('showCitations').checked;
      const citations = res.citations || [];
      if (showCitations && citations.length) {
        citationsWrap.style.display = '';
        setCitationCount(citations.length);
        renderCitations(citationsBox, citations);
      } else {
        citationsBox.textContent = '';
        citationsWrap.style.display = 'none';
        setCitationCount(0);
      }
    } catch (err) {
      removeTyping(typingNode);
      appendMsg(log, 'assistant', `Error: ${err.message || err}`);
    } finally {
      send.disabled = false;
      send.innerHTML = '<i class="bi bi-send"></i> Send';
    }
  });

  const shell = el('div', 'chat-shell');
  shell.appendChild(log);
  shell.appendChild(form);

  body.appendChild(settings);
  body.appendChild(shell);
  card.appendChild(body);

  const howtoBtn = howto.querySelector('#howtoToggle');
  const howtoBody = howto.querySelector('#howtoBody');
  howtoBtn.addEventListener('click', () => {
    const hidden = howtoBody.style.display === 'none';
    howtoBody.style.display = hidden ? '' : 'none';
    howtoBtn.textContent = hidden ? 'Hide' : 'Show';
  });

  appendMsg(log, 'assistant', 'Ready. Ask a question to start.');
  citationsBox.textContent = '';

  async function loadModels() {
    modelSelect.innerHTML = '';
    const provider = llmSelect.value;

    // Persist selection per provider
    const key = `pa3_${provider}_model`;
    const saved = localStorage.getItem(key);

    try {
      if (provider === 'ollama') {
        const data = await api.listOllamaModels();
        const models = (data?.chatModels || []).filter(Boolean);
        for (const name of models) {
          const opt = el('option', '');
          opt.value = name;
          opt.textContent = name;
          modelSelect.appendChild(opt);
        }
      } else {
        const data = await api.listAnthropicModels();
        const models = (data?.data || []).map((m) => m.id).filter(Boolean);
        for (const id of models) {
          const opt = el('option', '');
          opt.value = id;
          opt.textContent = id;
          modelSelect.appendChild(opt);
        }
      }
    } catch (e) {
      const opt = el('option', '');
      opt.value = '';
      opt.textContent = '(failed to load models)';
      modelSelect.appendChild(opt);
    }

    if (saved) modelSelect.value = saved;

    // First-run defaults (only when no saved selection exists)
    if (!saved && provider === 'ollama') {
      const preferred = 'mistral:latest';
      const hasPreferred = Array.from(modelSelect.options).some((o) => o.value === preferred);
      if (hasPreferred) modelSelect.value = preferred;
    }

    if (!modelSelect.value && modelSelect.options.length) modelSelect.selectedIndex = 0;
  }

  llmSelect.addEventListener('change', () => loadModels());
  modelSelect.addEventListener('change', () => {
    const provider = llmSelect.value;
    localStorage.setItem(`pa3_${provider}_model`, modelSelect.value);
  });

  loadModels();
  autoGrow(input);

}

