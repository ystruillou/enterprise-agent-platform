// Page de démonstration : connexion, choix d'un assistant, questions, coûts du jour.
// Tout le texte venu du serveur est inséré par textContent, jamais comme HTML.
'use strict';

const $ = id => document.getElementById(id);

const euros = new Intl.NumberFormat('fr-FR', { style: 'currency', currency: 'EUR', minimumFractionDigits: 2, maximumFractionDigits: 6 });
const integer = new Intl.NumberFormat('fr-FR');
const longDate = new Intl.DateTimeFormat('fr-FR', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });

const STATUS = { Idea: 'idée', Design: 'conception', Pilot: 'pilote', Production: 'production', Retired: 'retiré' };
const RISK = { Minimal: 'AI Act : risque minimal', Limited: 'AI Act : risque limité', High: 'AI Act : risque élevé' };
const EXAMPLES = {
  'sav-produit': 'Quel est le délai pour retourner un produit ?',
  'conformite-promo': 'Relisez ce texte : « Notre bouilloire est la meilleure du marché, garantie à vie ! »',
};

let agents = [];
let selected = null;
let isAdmin = false;
let me = null;

// En développement (mode Header), l'identité est déclarée par la page.
const devUserId = (() => {
  try {
    let u = localStorage.getItem('eap-user');
    if (!u) { u = 'demo-' + Math.random().toString(36).slice(2, 8); localStorage.setItem('eap-user', u); }
    return u;
  } catch { return 'demo'; }
})();

// En mode Header, chaque appel porte l'identité déclarée ; dans les autres modes, le serveur ignore cet en-tête.
function api(path, options = {}) {
  return fetch(path, { ...options, headers: { 'X-User-Id': devUserId, ...options.headers } });
}

function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  const { attrs, ...rest } = props;
  Object.assign(node, rest);
  for (const [k, v] of Object.entries(attrs ?? {})) node.setAttribute(k, v);
  for (const c of children) if (c != null) node.append(c);
  return node;
}

function isoDate(day) { return day ? longDate.format(new Date(day + 'T00:00:00Z')) : ''; }

// --- Identité ---------------------------------------------------------------

async function loadMe() {
  const r = await api('/me');
  if (r.status === 401) { $('login-zone').hidden = false; $('app').hidden = true; $('who').replaceChildren(); return false; }
  me = await r.json();
  isAdmin = me.isAdmin;

  const name = me.authMode === 'Iap' ? me.email : me.authMode === 'Local' ? me.userId : `${me.userId} (développement)`;
  const who = [el('span', { textContent: name })];
  if (me.isAdmin) who.push(el('span', { className: 'badge', textContent: 'administrateur' }));
  if (me.authMode === 'Local') who.push(el('button', { className: 'link-button', type: 'button', textContent: 'Se déconnecter', onclick: logout }));
  $('who').replaceChildren(...who);

  $('login-zone').hidden = true; $('app').hidden = false;
  $('scope').hidden = !isAdmin;
  loadUsage();
  return true;
}

async function login(event) {
  event.preventDefault();
  $('login-error').textContent = '';
  const r = await fetch('/auth/login', {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ userId: $('login-user').value, password: $('login-password').value }),
  });
  $('login-password').value = '';
  if (r.status === 404) { $('login-error').textContent = 'Connexion par mot de passe non activée sur ce serveur.'; return; }
  if (!r.ok) { $('login-error').textContent = r.status === 429 ? 'Trop de tentatives : réessayez dans quelques minutes.' : 'Identifiant ou mot de passe incorrect.'; return; }
  start();
}

async function logout() { await fetch('/auth/logout', { method: 'POST' }); location.reload(); }

// --- Assistants -------------------------------------------------------------

async function loadAgents() {
  agents = await (await api('/agents')).json();
  $('agents').replaceChildren(...agents.map(a => el('button', {
    type: 'button', className: 'agent', onclick: () => select(a.id), attrs: { role: 'radio', 'data-id': a.id },
  },
  el('h3', { textContent: a.name }),
  el('span', { className: 'agent-tags' },
    el('span', { className: 'badge status', textContent: STATUS[a.status] ?? a.status }),
    el('span', { className: 'badge', textContent: RISK[a.risk?.aiAct] ?? a.risk?.aiAct ?? '' })),
  el('p', { textContent: a.purpose }))));
  if (agents.length) select(agents[0].id);
}

function select(id) {
  selected = agents.find(a => a.id === id);
  for (const b of $('agents').children) b.setAttribute('aria-checked', String(b.dataset.id === id));
  const example = EXAMPLES[id];
  $('input').placeholder = example ? `Ex. : ${example}` : 'Votre question';
  $('example').hidden = !example;
  $('example').textContent = 'Essayer l\'exemple';
}

// --- Questions --------------------------------------------------------------

async function send(event) {
  event?.preventDefault();
  const message = $('input').value.trim();
  if (!message || !selected) return;
  const agent = selected;

  $('send').disabled = true;
  const block = el('article', { className: 'exchange pending' },
    el('p', { className: 'question' }, el('span', { className: 'question-agent', textContent: agent.name }), message),
    el('p', { className: 'answer', textContent: 'L\'assistant rédige sa réponse…' }));
  $('log').prepend(block);

  try {
    const r = await api(`/agents/${encodeURIComponent(agent.id)}/chat`, {
      method: 'POST', headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ message }),
    });
    const data = await r.json().catch(() => ({}));
    block.classList.remove('pending');
    if (!r.ok) {
      block.classList.add('failed');
      block.querySelector('.answer').textContent = `Erreur ${r.status} : ${data.error ?? 'réponse illisible'}`;
      return;
    }
    $('input').value = '';
    block.querySelector('.answer').textContent = data.answer;
    const u = data.usage;
    block.append(el('div', { className: 'meta' },
      el('span', {}, el('b', { textContent: euros.format(u.costEur) }), u.costEstimated ? ' (tarif inconnu)' : ''),
      el('span', { textContent: `${u.provider} / ${u.model}` }),
      el('span', { textContent: `${integer.format(u.inputTokens)} + ${integer.format(u.outputTokens)} tokens` }),
      el('span', { textContent: `${(u.latencyMs / 1000).toLocaleString('fr-FR', { maximumFractionDigits: 1 })} s` }),
      el('span', { textContent: `sources : ${data.sources.join(', ') || 'aucune'}` }),
      el('span', { textContent: `trace ${data.traceId.slice(0, 12)}`, title: data.traceId })));
  } catch {
    block.classList.remove('pending'); block.classList.add('failed');
    block.querySelector('.answer').textContent = 'Le serveur ne répond pas. Réessayez dans un instant.';
  } finally {
    $('send').disabled = false;
    loadUsage();
  }
}

// --- Coûts ------------------------------------------------------------------

async function loadUsage() {
  const scope = isAdmin ? $('scope').value : 'me';
  const r = await api(`/finops/usage?scope=${scope}`);
  if (!r.ok) return;
  const u = await r.json();
  const requests = u.lines.reduce((n, l) => n + l.requests, 0);

  $('usage-title').textContent = u.scope === 'all' ? 'Coûts du jour, tous les utilisateurs' : 'Mes coûts du jour';
  $('total').textContent = euros.format(u.totalEur);
  $('total-caption').textContent = `${integer.format(requests)} requête${requests > 1 ? 's' : ''} le ${isoDate(u.day)} (UTC)`;
  $('usage').replaceChildren(...(u.lines.length
    ? u.lines.map(l => el('tr', {},
        el('td', {}, l.agentId, el('small', { textContent: `${l.provider} / ${l.model}` })),
        el('td', { className: 'num', textContent: integer.format(l.requests) }),
        el('td', { className: 'num', textContent: integer.format(l.inputTokens + l.outputTokens) }),
        el('td', { className: 'num', textContent: euros.format(l.costEur) })))
    : [el('tr', { className: 'empty' }, el('td', { colSpan: 4, textContent: 'Aucune requête aujourd\'hui.' }))]));
  showQuota(u);
  $('rate').textContent = `Montants convertis depuis le dollar, monnaie de facturation des fournisseurs : 1 $ = ${u.usdToEur.toLocaleString('fr-FR', { maximumFractionDigits: 5 })} €`
    + (u.rateDate ? ` (taux de référence BCE du ${isoDate(u.rateDate)}).` : '.')
    + ' Un modèle auto-hébergé est compté à 0 €.';
}

// Plafond de tokens du compte (compte de démonstration partagé, par exemple) : consommé / autorisé aujourd'hui.
function showQuota(report) {
  const limit = me?.dailyTokenLimit;
  $('quota').hidden = limit == null || report.scope !== 'me';
  if ($('quota').hidden) return;
  const used = report.lines.reduce((n, l) => n + l.inputTokens + l.outputTokens, 0);
  const left = Math.max(0, limit - used);
  $('quota').classList.toggle('full', left === 0);
  $('quota-text').textContent = left === 0
    ? `Quota du jour atteint (${integer.format(limit)} tokens). Il sera rétabli demain.`
    : `Quota du jour : ${integer.format(used)} / ${integer.format(limit)} tokens, il en reste ${integer.format(left)}.`;
  $('quota-fill').style.width = `${Math.min(100, used / limit * 100)}%`;
}

// --- Démarrage --------------------------------------------------------------

async function start() { if (await loadMe()) loadAgents(); }

$('login').addEventListener('submit', login);
$('ask').addEventListener('submit', send);
$('input').addEventListener('keydown', e => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) send(e); });
$('example').addEventListener('click', () => { if (selected && EXAMPLES[selected.id]) { $('input').value = EXAMPLES[selected.id]; $('input').focus(); } });
$('scope').addEventListener('change', loadUsage);
start();
