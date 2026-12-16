// TapaDelay - by revmpt · painel
(function () {
  'use strict';
  var $ = function (s, r) { return (r || document).querySelector(s); };
  var $$ = function (s, r) { return Array.prototype.slice.call((r || document).querySelectorAll(s)); };

  var S = null;
  var selected = 15;
  var lastNotice = -1;
  var lastCls = '', lastCur = 0;
  var isDock = false;

  function applyDock() {
    isDock = /[?&]dock/.test(location.search) || window.innerWidth < 640;
    document.body.classList.toggle('dock', isDock);
    if (isDock) showPage('painel');
    requestAnimationFrame(function () { moveSeg(); moveNav(); });
  }

  // ---------- API ----------
  function post(path, body) {
    return fetch(path, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', 'X-TapaDelay': '1' },
      body: JSON.stringify(body || {})
    }).then(function (r) { return r.json(); }).then(function (j) {
      if (j && j.ok === false && j.error) toast('error', j.error);
      return j;
    }).catch(function () { });
  }

  // ---------- Icones ----------
  var ICONS = {
    twitch: '<svg viewBox="0 0 24 24"><path d="M5 3.5h15v10l-4 4h-3.5L9.5 20.5v-3H5z"/><path d="M11 8v4M15.5 8v4"/></svg>',
    kick: '<svg viewBox="0 0 24 24"><path d="M6 4v16M18 4l-7.5 8L18 20"/></svg>',
    youtube: '<svg viewBox="0 0 24 24"><rect x="2.5" y="5.5" width="19" height="13" rx="4"/><path d="M10.5 9.3v5.4l4.6-2.7z"/></svg>',
    custom: '<svg viewBox="0 0 24 24"><path d="M9 15l6-6"/><path d="M11 6l1.5-1.5a4.2 4.2 0 0 1 6 6L17 12"/><path d="M13 18l-1.5 1.5a4.2 4.2 0 0 1-6-6L7 12"/></svg>'
  };
  var EYE = '<svg viewBox="0 0 24 24"><path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/></svg>';

  // ---------- Formatos ----------
  function fmtSec(s) { s = Math.round(s); return s >= 60 && s % 60 === 0 ? (s / 60) + ' min' : s + 's'; }
  function fmtTime(t) { t = Math.max(0, Math.round(t)); var h = Math.floor(t / 3600), m = Math.floor(t / 60) % 60, s = t % 60; return (h < 10 ? '0' : '') + h + ':' + (m < 10 ? '0' : '') + m + ':' + (s < 10 ? '0' : '') + s; }
  function fmtRate(k) { if (!k) return '—'; return (k / 1000).toFixed(1).replace('.', ',') + ' Mb/s'; }
  function esc(s) { return String(s == null ? '' : s).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; }); }
  function setText(el, t) { if (el && el.textContent !== t) el.textContent = t; }
  function swapText(el, t) {
    if (!el || el.textContent === t) return;
    if (el._t) clearTimeout(el._t);
    el.classList.add('swap');
    el._t = setTimeout(function () { el.textContent = t; el.classList.remove('swap'); }, 160);
  }

  // ---------- Efeito de clique ----------
  document.addEventListener('pointerdown', function (e) {
    var b = e.target.closest('.btn');
    if (!b || b.disabled) return;
    var r = b.getBoundingClientRect(), d = Math.max(r.width, r.height);
    var s = document.createElement('span');
    s.className = 'rip';
    s.style.width = s.style.height = d + 'px';
    s.style.left = (e.clientX - r.left - d / 2) + 'px';
    s.style.top = (e.clientY - r.top - d / 2) + 'px';
    b.appendChild(s);
    setTimeout(function () { if (s.parentNode) s.parentNode.removeChild(s); }, 650);
  });

  // ---------- Numero grande ----------
  var shown = 0, target = 0, anim = null, finalT = null;
  function animateBig(to) {
    to = Math.round(to);
    if (to === target) return;
    target = to;
    var from = shown, start = performance.now(), dur = 800;
    var big = $('#big');
    big.classList.remove('bump'); void big.offsetWidth; big.classList.add('bump');
    if (anim) cancelAnimationFrame(anim);
    clearTimeout(finalT);
    finalT = setTimeout(function () { if (anim) cancelAnimationFrame(anim); anim = null; shown = to; setText($('#bigNum'), String(to)); }, dur + 80);
    (function step(now) {
      var p = Math.min(1, (now - start) / dur), e = 1 - Math.pow(1 - p, 4);
      shown = from + (to - from) * e;
      setText($('#bigNum'), String(Math.round(shown)));
      if (p < 1) anim = requestAnimationFrame(step); else anim = null;
    })(start);
  }
  function pulseRing(red) {
    var r = $('#ring');
    r.className = 'ring' + (red ? ' red' : '');
    void r.offsetWidth;
    r.classList.add('go');
  }

  // ---------- Navegacao ----------
  function showPage(name) {
    $$('.page').forEach(function (p) { p.classList.toggle('active', p.getAttribute('data-page') === name); });
    $$('.nav-item').forEach(function (b) { b.classList.toggle('active', b.getAttribute('data-page') === name); });
    moveNav();
    if (name === 'plataformas') renderPlatforms();
    if (name === 'atalhos') renderHotkeys();
    if (name === 'ajustes') renderSettings(true);
    if (name === 'painel') requestAnimationFrame(moveSeg);
    tourPageShown(name);
  }
  function moveNav() {
    var a = $('.nav-item.active'), ind = $('#navInd');
    if (!a || !ind) return;
    ind.style.transform = 'translateY(' + a.offsetTop + 'px)';
    ind.style.height = a.offsetHeight + 'px';
  }
  $$('.nav-item').forEach(function (b) { b.addEventListener('click', function () { showPage(b.getAttribute('data-page')); }); });

  // ---------- Tempos ----------
  function renderPresets(list) {
    var seg = $('#presets');
    if (seg.getAttribute('data-l') === list.join(',')) return;
    seg.setAttribute('data-l', list.join(','));
    $$('button', seg).forEach(function (b) { seg.removeChild(b); });
    list.forEach(function (s) {
      var b = document.createElement('button');
      b.setAttribute('data-s', s);
      b.textContent = fmtSec(s);
      seg.appendChild(b);
    });
    setSelected(selected, false);
  }
  function moveSeg() {
    var seg = $('#presets'), ind = $('.seg-ind', seg), a = $('button.active', seg);
    if (!a || !a.offsetWidth) return;
    ind.style.width = a.offsetWidth + 'px';
    ind.style.transform = 'translateX(' + (a.offsetLeft - 4) + 'px)';
    ind.style.left = '4px';
  }
  function setSelected(s, fromUser) {
    selected = s;
    $$('#presets button').forEach(function (b) { b.classList.toggle('active', +b.getAttribute('data-s') === s); });
    moveSeg();
    if (fromUser) post('/api/select', { seconds: s });
    renderControls();
  }
  $('#presets').addEventListener('click', function (e) {
    var b = e.target.closest('button');
    if (b) setSelected(+b.getAttribute('data-s'), true);
  });

  // ---------- Botoes ----------
  $('#addBtn').addEventListener('click', function () { post('/api/add'); });
  $('#removeBtn').addEventListener('click', function () { post('/api/remove'); });

  function liveDests() { return S ? S.dests.filter(function (d) { return d.state === 'live'; }) : []; }
  function currentDelay() {
    var l = liveDests();
    // o salto cai no quadro-chave mais proximo (fica ~0,5 s a mais): mostra o tempo escolhido
    return l.length ? Math.max.apply(null, l.map(function (d) { return d.target > 0 && Math.abs(d.delay - d.target) < 2.5 ? d.target : d.delay; })) : 0;
  }
  function currentTarget() {
    var l = liveDests();
    return l.length ? Math.max.apply(null, l.map(function (d) { return d.target; })) : 0;
  }

  function renderControls() {
    if (!S) return;
    var anyLive = liveDests().length > 0;
    var cur = currentDelay(), tgt = currentTarget();
    var pend = S.pending && S.pending.sec > 0;
    var add = $('#addBtn'), fill = $('#addFill');
    var label;
    add.classList.toggle('busy', !!pend);
    if (pend) {
      var p = Math.max(0, Math.min(1, 1 - S.pending.readyIn / S.pending.sec));
      fill.style.width = (p * 100) + '%';
      label = 'Preparando ' + fmtSec(S.pending.sec) + '… ' + Math.ceil(S.pending.readyIn) + 's';
      add.disabled = false;
    } else {
      fill.style.width = '0';
      if (!anyLive) { label = 'Adicionar delay'; add.disabled = true; }
      else if (cur > 0.5 && tgt === selected) { label = 'Delay de ' + fmtSec(selected) + ' ativo'; add.disabled = true; }
      else if (cur > 0.5) { label = 'Trocar para ' + fmtSec(selected); add.disabled = false; }
      else { label = 'Adicionar delay'; add.disabled = false; }
    }
    if (pend) setText($('#addLabel'), label); else swapText($('#addLabel'), label);
    $('#removeBtn').disabled = !(anyLive && (cur > 0.5 || pend));
  }

  // ---------- Status / hero ----------
  function renderHero() {
    var inp = S.input, live = liveDests(), anyLive = live.length > 0;
    var cur = currentDelay(), pend = S.pending && S.pending.sec > 0;
    var cls, txt, sub;
    if (inp.state === 'waiting') { cls = 'st-wait'; txt = 'AGUARDANDO O OBS'; sub = 'Inicie a transmissão no OBS — o TapaDelay entra junto.'; }
    else if (inp.state === 'draining') { cls = 'st-drain'; txt = 'ENCERRANDO'; sub = 'O OBS parou. Terminando de enviar o que estava no delay.'; }
    else if (!anyLive) {
      var conn = S.dests.some(function (d) { return d.state === 'connecting'; });
      var err = S.dests.some(function (d) { return d.state === 'error'; });
      cls = 'st-wait'; txt = conn ? 'CONECTANDO…' : 'OBS CONECTADO';
      sub = err ? 'Uma plataforma deu erro — veja abaixo.' : (conn ? 'Entrando no ar…' : 'Nenhuma plataforma ativada — ative em Plataformas.');
    }
    else if (pend) { cls = 'st-prep'; txt = 'PREPARANDO DELAY'; sub = 'Guardando a live pra aplicar ' + fmtSec(S.pending.sec) + ' sem travar nada.'; }
    else if (cur > 0.5) { cls = 'st-delay'; txt = 'COM DELAY · ' + fmtSec(cur).toUpperCase(); sub = 'O público está ' + fmtSec(cur) + ' atrás de você.'; }
    else { cls = 'st-live'; txt = 'AO VIVO'; sub = 'Ao vivo, sem delay.'; }
    if (inp.stale) sub = 'O OBS parou de mandar imagem — verifique o OBS.';

    var hero = $('#hero');
    if (cls !== lastCls) {
      hero.className = 'hero card ' + cls;
      var st = $('#status'); st.classList.remove('flip'); void st.offsetWidth; st.classList.add('flip');
      lastCls = cls;
    }
    setText($('#statusText'), txt);
    swapText($('#heroSub'), sub);
    var shownCur = anyLive ? Math.round(cur) : 0;
    if (shownCur > 0 && lastCur === 0) pulseRing(false);
    if (shownCur === 0 && lastCur > 0) pulseRing(true);
    lastCur = shownCur;
    animateBig(shownCur);

    var dotCls = cls === 'st-live' ? 'live' : (cls === 'st-delay' || cls === 'st-prep') ? 'delayed' : cls === 'st-drain' ? 'draining' : '';
    $('#sideDot').className = 'dot ' + dotCls;
    setText($('#sideText'), cls === 'st-wait' && inp.state === 'waiting' ? 'Aguardando o OBS' : txt.charAt(0) + txt.slice(1).toLowerCase());
    setText($('#chipIn'), inp.state === 'live' ? fmtRate(inp.kbps) : '—');
    setText($('#chipTime'), fmtTime(inp.uptime));
  }

  // ---------- Cards das plataformas ----------
  function renderDests() {
    var grid = $('#destGrid');
    var list = S.dests.filter(function (d) { return d.enabled || d.running; });
    var ids = list.map(function (d) { return d.id; }).join(',');
    if (grid.getAttribute('data-ids') !== ids) {
      grid.setAttribute('data-ids', ids);
      if (!list.length) {
        grid.innerHTML = '<div class="dest-empty">Nenhuma plataforma ativada.<br><button class="btn sm" id="goPlat">Ativar plataformas</button></div>';
        $('#goPlat').addEventListener('click', function () { showPage('plataformas'); });
        return;
      }
      grid.innerHTML = list.map(function (d, i) {
        return '<div class="card dest" data-id="' + d.id + '" style="animation-delay:' + (i * 0.07) + 's">' +
          '<div class="p-ico">' + (ICONS[d.id] || ICONS.custom) + '</div>' +
          '<div class="dest-info"><div class="dest-name"></div><div class="dest-text"></div></div>' +
          '<span class="badge"></span></div>';
      }).join('');
      $$('.dest', grid).forEach(function (c) {
        c.addEventListener('click', function () { if (c.classList.contains('needs')) openPlatform(c.getAttribute('data-id')); });
      });
    }
    list.forEach(function (d) {
      var card = $('.dest[data-id="' + d.id + '"]', grid);
      if (!card) return;
      var on = d.state === 'live', del = on && d.delay > 0.5;
      card.classList.toggle('on', on);
      card.classList.toggle('delayed', del);
      card.classList.toggle('err', d.state === 'error');
      setText($('.dest-name', card), d.name);
      var b = $('.badge', card), bc = '', bt;
      var dd = d.target > 0 && Math.abs(d.delay - d.target) < 2.5 ? d.target : d.delay;
      if (on) { bc = del ? 'delayed' : 'live'; bt = del ? fmtSec(dd).toUpperCase() + ' DE DELAY' : 'AO VIVO'; }
      else if (d.state === 'connecting') { bc = 'connecting'; bt = 'CONECTANDO'; }
      else if (d.state === 'error') { bc = 'error'; bt = 'ERRO'; }
      var missing = d.state === 'off' && (!d.url || !(d.keySet || (d.id === 'twitch' && d.useObsKey)));
      if (!on && d.state !== 'connecting' && d.state !== 'error') { bc = missing ? 'warn' : ''; bt = missing ? (d.url ? 'FALTA A CHAVE' : 'FALTA O SERVIDOR') : 'AGUARDANDO'; }
      // um plugin do OBS (Aitum...) manda pra mesma plataforma com a mesma chave
      var clash = d.conflict && d.enabled && !on && d.state !== 'connecting' && !missing;
      if (clash) { bc = 'warn'; bt = 'CONFLITO'; }
      b.className = 'badge ' + bc;
      setText(b, bt);
      card.classList.toggle('needs', missing);
      card.title = missing ? 'Clique pra configurar esta plataforma' : '';
      var txt;
      if (on && d.hint) txt = 'Caiu várias vezes: outra coisa pode estar usando a chave da ' + d.name;
      else if (on) txt = fmtRate(d.kbps) + ' · no ar há ' + fmtTime(d.liveFor).replace(/^00:/, '');
      else if (missing) txt = 'Clique aqui pra colocar ' + (d.url ? 'a chave' : 'o servidor');
      else if (clash) txt = d.conflict + ' também usa esta chave: tire a ' + d.name + ' de lá';
      if (clash) card.title = 'Se o ' + d.conflict + ' ligar junto, a live da ' + d.name + ' fica reiniciando. Deixe só o TapaDelay mandar pra ela.';
      else if (d.state === 'off') txt = S.input.state === 'waiting' ? 'Entra no ar quando você iniciar no OBS' : d.text;
      else txt = d.text;
      setText($('.dest-text', card), txt);
      if (on && d.hint) card.title = 'Veja se um plugin de multistream (Aitum…) ou outro app está mandando pra ' + d.name + ' com a mesma chave';
    });
  }

  // ---------- Pagina Plataformas ----------
  var HELP = {
    twitch: 'O servidor padrão escolhe sozinho o mais perto de você. A chave fica no OBS (Configurações → Transmissão).',
    kick: 'No site da Kick: Painel do criador → Configurações → Chave de stream. Copie a “URL do stream” (rtmps://…) e a “Chave do stream”.',
    youtube: 'No YouTube Studio: Criar → Transmitir ao vivo → Chave da transmissão. O servidor padrão já está preenchido.',
    custom: 'Qualquer servidor RTMP/RTMPS (Facebook, Restream, um servidor seu…).'
  };
  function openPlatform(id) {
    if (isDock) { post('/api/open-panel'); return; } // no dock do OBS abre a janela do app
    showPage('plataformas');
    var c = $('.plat[data-id="' + id + '"]');
    if (!c) return;
    c.scrollIntoView({ behavior: 'smooth', block: 'center' });
    c.classList.remove('flash'); void c.offsetWidth; c.classList.add('flash');
    var url = $('.p-url', c), inp = $('.p-key', c);
    var target = !url.value ? url : (inp && $('.p-keyf', c).style.display !== 'none' ? inp : null);
    if (target) setTimeout(function () { target.focus(); }, 450);
  }

  function renderPlatforms() {
    if (!S) return;
    var box = $('#platList');
    box.innerHTML = S.dests.map(function (d, i) {
      var twitch = d.id === 'twitch';
      return '<div class="card plat' + (d.enabled ? ' open' : '') + '" data-id="' + d.id + '" style="animation-delay:' + (i * 0.06) + 's">' +
        '<div class="plat-head"><div class="p-ico">' + (ICONS[d.id] || ICONS.custom) + '</div>' +
        '<div><div class="dest-name">' + esc(d.name) + '</div><div class="sub">' + (d.enabled ? 'Ativada' : 'Desativada') + '</div></div>' +
        '<label class="switch" title="Usar esta plataforma"><input type="checkbox" class="p-en"' + (d.enabled ? ' checked' : '') + '><span></span></label></div>' +
        '<div class="plat-body"><div class="plat-inner"><div class="plat-form">' +
        (d.id === 'custom' ? '<label class="field"><span>NOME</span><div class="input"><input class="p-name" value="' + esc(d.name) + '" placeholder="Ex.: Facebook"></div></label>' : '') +
        '<label class="field"><span>SERVIDOR</span><div class="input"><input class="p-url" spellcheck="false" value="' + esc(d.url) + '" placeholder="rtmp://… ou rtmps://…"></div></label>' +
        (twitch ? '<div class="inline-check"><label class="switch"><input type="checkbox" class="p-obs"' + (d.useObsKey ? ' checked' : '') + '><span></span></label>Usar a chave que está no OBS</div>' : '') +
        '<label class="field p-keyf"' + (twitch && d.useObsKey ? ' style="display:none"' : '') + '><span>CHAVE DA STREAM</span><div class="input"><input class="p-key" type="password" spellcheck="false" autocomplete="off" placeholder="' + (d.keySet ? 'Chave salva (criptografada) — cole outra pra trocar' : 'Cole a chave aqui') + '"><button class="eye" type="button" title="Mostrar">' + EYE + '</button></div></label>' +
        '<div class="hint">' + HELP[d.id] + '</div>' +
        '<div class="plat-actions"><button class="btn sm primary p-save">Salvar</button>' +
        (d.keySet ? '<button class="btn sm ghost p-clear">Apagar chave</button>' : '') +
        '<span class="saved">Salvo ✓</span></div>' +
        '</div></div></div></div>';
    }).join('');
    $$('.plat', box).forEach(function (card) {
      var id = card.getAttribute('data-id');
      $('.p-en', card).addEventListener('change', function () {
        card.classList.toggle('open', this.checked);
        setText($('.sub', card), this.checked ? 'Ativada' : 'Desativada');
        post('/api/platform', { id: id, enabled: this.checked });
      });
      var obs = $('.p-obs', card);
      if (obs) obs.addEventListener('change', function () { $('.p-keyf', card).style.display = this.checked ? 'none' : ''; });
      $('.eye', card).addEventListener('click', function () { var k = $('.p-key', card); k.type = k.type === 'password' ? 'text' : 'password'; });
      $('.p-save', card).addEventListener('click', function () {
        var body = { id: id, url: $('.p-url', card).value };
        var k = $('.p-key', card).value; if (k) body.key = k;
        if (obs) body.useObsKey = obs.checked;
        var nm = $('.p-name', card); if (nm) body.name = nm.value;
        post('/api/platform', body).then(function (j) {
          if (j && j.ok) {
            $('.p-key', card).value = '';
            var sv = $('.saved', card); sv.classList.add('show');
            setTimeout(function () { sv.classList.remove('show'); renderPlatforms(); }, 1100);
          }
        });
      });
      var clr = $('.p-clear', card);
      if (clr) clr.addEventListener('click', function () { post('/api/platform', { id: id, clearKey: true }).then(function () { setTimeout(renderPlatforms, 300); }); });
    });
  }

  // ---------- Pagina Atalhos ----------
  var HK = [
    ['add', 'Adicionar delay', 'Liga o delay no tempo escolhido no painel.'],
    ['remove', 'Tirar delay', 'Volta pro ao vivo na hora.']
  ];
  var recording = null;
  function keycapHtml(c) {
    if (!c) return '<span class="none">Sem atalho</span>';
    return c.split('+').map(function (k) { return '<kbd>' + esc(k) + '</kbd>'; }).join('<span class="plus">+</span>');
  }
  function renderHotkeys() {
    if (!S) return;
    $('#hkList').innerHTML = HK.map(function (h) {
      var err = S.hotkeyErrors && S.hotkeyErrors[h[0]];
      return '<div class="hk" data-a="' + h[0] + '"><div><div class="hk-t">' + h[1] + '</div><div class="hk-d">' + h[2] + '</div>' +
        (err ? '<div class="hk-err">' + esc(err) + '</div>' : '') + '</div>' +
        '<button class="keycap" title="Clique e aperte a combinação. Esc cancela, Backspace apaga.">' + keycapHtml(S.hotkeys[h[0]]) + '</button></div>';
    }).join('');
    $$('.keycap', $('#hkList')).forEach(function (k) {
      k.addEventListener('click', function () {
        if (recording) recording.classList.remove('recording');
        recording = k;
        k.classList.add('recording');
        k.innerHTML = '<span>Aperte a combinação…</span>';
      });
    });
  }
  function codeToKey(e) {
    var c = e.code || '';
    if (/^Key[A-Z]$/.test(c)) return c.slice(3);
    if (/^Digit[0-9]$/.test(c)) return c.slice(5);
    if (/^Numpad[0-9]$/.test(c)) return 'Num' + c.slice(6);
    if (/^F([1-9]|1[0-9]|2[0-4])$/.test(c)) return c;
    if (['PageUp', 'PageDown', 'Home', 'End', 'Insert'].indexOf(c) >= 0) return c;
    return null;
  }
  document.addEventListener('keydown', function (e) {
    if (!recording) return;
    e.preventDefault();
    var a = recording.parentNode.getAttribute('data-a');
    if (e.key === 'Escape') { recording = null; renderHotkeys(); return; }
    if (e.key === 'Backspace' || e.key === 'Delete') { save(''); return; }
    var k = codeToKey(e);
    if (!k) return;
    var mods = [];
    if (e.ctrlKey) mods.push('Ctrl');
    if (e.altKey) mods.push('Alt');
    if (e.shiftKey) mods.push('Shift');
    if (!mods.length && !/^F/.test(k)) { toast('warn', 'Use Ctrl, Alt ou Shift junto (ou uma tecla F1–F24) pra não atrapalhar no jogo.'); return; }
    save(mods.concat([k]).join('+'));
    function save(combo) {
      var body = {}; body[a] = combo;
      S.hotkeys[a] = combo;
      recording = null;
      post('/api/hotkeys', body).then(function () { setTimeout(renderHotkeys, 300); });
      renderHotkeys();
    }
  });
  $('#hkReset').addEventListener('click', function () { post('/api/hotkeys', { reset: true }).then(function () { setTimeout(renderHotkeys, 300); }); });

  // ---------- Pagina Configuracoes ----------
  function renderSettings(force) {
    if (!S) return;
    if (force) {
      $('#autostart').checked = !!S.autostart;
      $('#rtmpPort').value = S.rtmpPort;
      $('#httpPort').value = S.httpPort;
    }
    renderUpdate();
  }
  function renderUpdate() {
    var u = S && S.update;
    if (!u) return;
    var t;
    switch (u.status) {
      case 'checking': t = 'Procurando versão nova…'; break;
      case 'downloading': t = 'Baixando a versão ' + u.latest + '…'; break;
      case 'ready': t = 'Versão ' + u.latest + ' pronta. ' + (S.input.state === 'waiting' ? 'Instala sozinha em instantes, ou clique em Atualizar agora.' : 'Instala sozinha quando a live acabar.'); break;
      case 'error': t = 'Não deu pra procurar: ' + u.message; break;
      case 'none': t = 'Ainda não tem nenhuma versão publicada no GitHub.'; break;
      default: t = 'Você está na versão mais nova (' + S.v + ').';
    }
    setText($('#updText'), t);
    $('#updApply').style.display = u.status === 'ready' ? '' : 'none';
    $('#updApply').disabled = S.input.state !== 'waiting';
    $('#updCheck').disabled = u.status === 'checking' || u.status === 'downloading';
    var au = $('#autoUpdate');
    if (document.activeElement !== au) au.checked = !!u.auto;
  }
  $('#autostart').addEventListener('change', function () { post('/api/settings', { autostart: this.checked }); });
  $('#autoUpdate').addEventListener('change', function () { post('/api/settings', { autoUpdate: this.checked }); });
  $('#updCheck').addEventListener('click', function () { post('/api/update/check'); });
  $('#updApply').addEventListener('click', function () { post('/api/update/apply'); });
  $('#savePorts').addEventListener('click', function () {
    post('/api/settings', { rtmpPort: +$('#rtmpPort').value, httpPort: +$('#httpPort').value }).then(function (j) {
      if (j && j.restart) toast('info', 'Salvo. Feche e abra o TapaDelay pra usar as portas novas (e atualize o OBS).');
      else if (j && j.ok) toast('ok', 'Nada mudou.');
    });
  });

  // ---------- Copiar ----------
  $$('[data-copy]').forEach(function (b) {
    b.addEventListener('click', function () {
      var t = $('#' + b.getAttribute('data-copy')).textContent;
      var done = function () { var o = b.textContent; b.textContent = 'Copiado ✓'; setTimeout(function () { b.textContent = o; }, 1400); };
      if (navigator.clipboard) navigator.clipboard.writeText(t).then(done, function () { fallbackCopy(t); done(); });
      else { fallbackCopy(t); done(); }
    });
  });
  function fallbackCopy(t) {
    var ta = document.createElement('textarea'); ta.value = t; document.body.appendChild(ta); ta.select();
    try { document.execCommand('copy'); } catch (e) { }
    document.body.removeChild(ta);
  }

  // ---------- Fechar durante a live ----------
  window.TD = {
    confirmClose: function () { $('#closeModal').classList.add('show'); }
  };
  $('#stayBtn').addEventListener('click', function () { $('#closeModal').classList.remove('show'); });
  $('#closeAnyway').addEventListener('click', function () { post('/api/quit'); });
  $('#closeModal').addEventListener('click', function (e) { if (e.target === this) this.classList.remove('show'); });

  // ---------- Avisos ----------
  function toast(kind, text) {
    var box = $('#toasts');
    var el = document.createElement('div');
    el.className = 'toast ' + kind;
    el.innerHTML = '<span class="dot"></span><span>' + esc(text) + '</span>';
    box.appendChild(el);
    while (box.children.length > 3) box.removeChild(box.firstChild);
    setTimeout(function () { el.classList.add('out'); setTimeout(function () { if (el.parentNode) el.parentNode.removeChild(el); }, 380); }, 4200);
  }

  // O seletor acompanha o delay que esta no ar: quando um delay entra (pelo painel,
  // pelo atalho ou pelo D6), ou quando o painel abre com delay ligado, o tempo
  // dele fica selecionado. O botao desse tempo ganha uma bolinha "no ar".
  var airing = null;
  function syncAiring(st) {
    var pend = st.pending && st.pending.sec > 0 ? st.pending.sec : 0;
    var tgt = pend ? 0 : currentTarget();
    var follow = pend || tgt; // o que esta sendo preparado ou o que esta no ar
    if (follow !== airing) {
      if (follow > 0 && st.presets.indexOf(follow) >= 0 && follow !== selected) setSelected(follow, true);
      airing = follow;
    }
    $$('#presets button').forEach(function (b) {
      var on = tgt > 0 && +b.getAttribute('data-s') === tgt;
      b.classList.toggle('airing', on);
      b.title = on ? 'Este é o delay que está no ar agora' : '';
    });
  }

  // ---------- Conferencia do OBS ----------
  var obsPrev = {};
  function encName(e) {
    // nomes do OBS: Avancado (obs_nvenc_h264_tex, h265_texture_amf, obs_qsv11_av1...)
    // e Simples (nvenc, amd_hevc, qsv_av1...)
    e = (e || '').toLowerCase();
    if (!e) return 'x264 (processador) H.264';
    var codec = /hevc|h265/.test(e) ? 'HEVC' : /av1/.test(e) ? 'AV1' : 'H.264';
    var who = /nvenc/.test(e) ? 'NVIDIA NVENC' : /amd|amf/.test(e) ? 'AMD' : /qsv/.test(e) ? 'Intel QuickSync' :
      /x264/.test(e) ? 'x264 (processador)' : /svt|aom/.test(e) ? 'processador' : /apple|vt_/.test(e) ? 'Apple' : e;
    return who + ' ' + codec;
  }
  function setRow(id, state, text) {
    var r = $('#' + id);
    var was = obsPrev[id];
    r.classList.toggle('ok', state === 'ok');
    r.classList.toggle('bad', state === 'bad');
    if (state === 'ok' && was && was !== 'ok') { r.classList.remove('pop'); void r.offsetWidth; r.classList.add('pop'); }
    obsPrev[id] = state;
    setText($('.oc-d', r), text);
  }
  function renderObs(st) {
    var o = st.obs;
    if (!o) return;
    var live = st.input.state !== 'waiting';
    if (!o.found) {
      ['ocServer', 'ocKey', 'ocKeyint', 'ocCodec', 'ocMulti'].forEach(function (id) { setRow(id, '', '—'); });
      setText($('#ocSub'), 'Não achei o OBS neste PC. Faça os passos abaixo na mão.');
      $('#ocBadge').className = 'badge'; setText($('#ocBadge'), 'NÃO ACHEI');
      $('#ocConfigure').style.display = 'none'; $('#ocUndo').style.display = 'none'; setText($('#ocHint'), '');
      $('#obsCheck').classList.remove('all-ok');
      return;
    }
    setRow('ocServer', o.serverOk ? 'ok' : 'bad', o.serverOk ? 'A live vai do OBS pro TapaDelay' : (o.service ? 'Hoje o OBS manda direto pra ' + o.service : o.server && /^rtmp/i.test(o.server) ? 'Hoje o OBS manda direto pra ' + o.server.replace(/^rtmps?:\/\//, '') : 'Ainda não configurado'));
    if (o.keyInApp) setRow('ocKey', o.keyOk ? 'ok' : 'bad', o.keyOk ? 'Salva aqui no TapaDelay, em Plataformas' : 'Cole a chave em Plataformas → Twitch e salve');
    else setRow('ocKey', o.keyOk ? 'ok' : 'bad', o.keyOk ? 'Colocada no OBS (fica só lá)' : (o.keySet ? 'Não parece ser da Twitch (ela começa com live_)' : 'Cole a chave da Twitch no OBS, em Transmissão'));
    setRow('ocKeyint', o.keyintOk ? 'ok' : 'bad', o.keyintOk ? (/advanced/i.test(o.mode) ? 'Certo: 2 s' : 'Modo Simples: o OBS já usa 2 s') : 'Hoje: ' + (o.keyintSec ? o.keyintSec + ' s' : 'automático') + '. Troque pra 2 em Saída');
    setRow('ocCodec', o.codecOk ? 'ok' : 'bad', o.codecOk ? encName(o.encoder) : encName(o.encoder) + ': troque pra H.264 em Saída');
    setRow('ocMulti', o.multitrack ? 'bad' : 'ok', o.multitrack ? 'Desmarque em Transmissão → Vídeo multifaixa' : 'Certo');
    // so aparece se tiver conflito: sem conflito, nada a mostrar
    var clashes = (st.dests || []).filter(function (d) { return d.enabled && d.conflict; });
    $('#ocPlugins').style.display = clashes.length ? '' : 'none';
    if (clashes.length) setRow('ocPlugins', 'bad', clashes.map(function (d) { return d.conflict + ' tem a chave da ' + d.name; }).join(' · ') + '. Tire de lá: o TapaDelay já manda, com delay');
    var all = o.serverOk && o.keyOk && o.keyintOk && o.codecOk && !o.multitrack && !clashes.length;
    var fixable = !o.serverOk || !o.keyintOk || o.multitrack;
    $('#obsCheck').classList.toggle('all-ok', all);
    $('#ocBadge').className = 'badge ' + (all ? 'ok' : 'warn');
    setText($('#ocBadge'), all ? 'TUDO CERTO' : 'FALTA AJUSTAR');
    setText($('#ocSub'), (o.running ? 'OBS aberto' : 'OBS fechado') + ' · perfil “' + o.profile + '”');
    var btn = $('#ocConfigure'), lbl;
    btn.style.display = '';
    if (!fixable) { lbl = all ? 'Tudo configurado' : 'Falta só a chave, no OBS'; btn.disabled = true; }
    else if (live) { lbl = 'Termine a live pra configurar'; btn.disabled = true; }
    else if (o.running) { lbl = 'Feche o OBS pra eu configurar'; btn.disabled = true; }
    else { lbl = 'Configurar o OBS pra mim'; btn.disabled = false; }
    if (!btn.classList.contains('busy')) swapText($('#ocConfigureLabel'), lbl);
    setText($('#ocHint'), fixable && o.running && !live ? 'O OBS precisa estar fechado, senão ele desfaz a mudança ao fechar.' : '');
    $('#ocUndo').style.display = o.canUndo && !o.running && !live ? '' : 'none';
  }
  $('#ocConfigure').addEventListener('click', function () {
    var b = this;
    b.classList.add('busy');
    setText($('#ocConfigureLabel'), 'Configurando…');
    post('/api/obs/configure').then(function () { setTimeout(function () { b.classList.remove('busy'); }, 400); });
  });
  $('#ocUndo').addEventListener('click', function () { post('/api/obs/undo'); });
  // Configuracoes: restaurar o OBS de antes do TapaDelay (clique duplo de confirmacao)
  var restoreArm = 0;
  $('#obsRestore').addEventListener('click', function () {
    var b = this;
    if (Date.now() - restoreArm > 4000) {
      restoreArm = Date.now();
      b.classList.add('danger');
      swapText($('.btn-label', b), 'Clique de novo pra confirmar');
      setTimeout(function () { if (Date.now() - restoreArm >= 4000) { b.classList.remove('danger'); swapText($('.btn-label', b), 'Restaurar'); } }, 4100);
      return;
    }
    restoreArm = 0;
    b.classList.remove('danger');
    swapText($('.btn-label', b), 'Restaurar');
    post('/api/obs/restore');
  });
  function renderRestore(st) {
    var o = st.obs || {}, live = st.input.state !== 'waiting', b = $('#obsRestore'), d = $('#obsRestoreText');
    var msg;
    if (!o.canUndo) { msg = 'O TapaDelay ainda não mexeu no seu OBS.'; b.disabled = true; }
    else if (live) { msg = 'Termine a live pra restaurar.'; b.disabled = true; }
    else if (o.running) { msg = 'Feche o OBS pra restaurar (senão ele desfaz ao fechar).'; b.disabled = true; }
    else { msg = 'Volta o servidor, a chave, o quadro-chave e o vídeo multifaixa pra como eram antes do TapaDelay mexer.'; b.disabled = false; }
    setText(d, msg);
  }

  // ---------- Tutorial ----------
  var TOTAL = 5;
  var TOUR = [null,
    { nav: 'conectar', navLabel: 'Conectar ao OBS', target: '#obsCheck', title: 'Conecte o OBS',
      text: function (o) {
        if (!o.found) return 'Não achei o OBS neste PC. No OBS, em <b>Configurações → Transmissão</b>, escolha <b>Personalizado…</b> e cole o servidor que está mais abaixo.';
        if (o.running) return 'Feche o OBS e clique em <b>Configurar o OBS pra mim</b>. Ou, com ele aberto, vá em <b>Configurações → Transmissão</b>, escolha <b>Personalizado…</b> e cole o servidor que está mais abaixo.';
        return 'Clique em <b>Configurar o OBS pra mim</b>. Eu ajusto o servidor e o quadro-chave e mantenho a sua chave.';
      },
      done: function (o) { return o.serverOk; }, wait: 'Esperando o OBS ficar certo…', ok: 'OBS conectado!' },
    { nav: 'conectar', navLabel: 'Conectar ao OBS', target: '#ocKey', title: 'Sua chave da Twitch',
      text: function (o) {
        if (o.keyInApp) return 'Você escolheu guardar a chave aqui no TapaDelay. Em <b>Plataformas → Twitch</b>, cole a chave e clique em <b>Salvar</b>. Ela fica em <b>dashboard.twitch.tv → Configurações → Transmissão</b>.';
        return (o.keySet ? 'A chave que está no OBS não parece ser da Twitch. ' : '') +
          'No OBS, em <b>Configurações → Transmissão</b>, cole a sua chave em <b>Chave de transmissão</b> e clique em Aplicar. Ela fica em <b>dashboard.twitch.tv → Configurações → Transmissão</b> e começa com <b>live_</b>.';
      },
      done: function (o) { return o.keyOk; }, wait: 'Esperando a chave aparecer no OBS…', ok: 'Chave no lugar!' },
    { nav: 'conectar', navLabel: 'Conectar ao OBS', target: '#ocKeyint', title: 'Quadro-chave de 2 s',
      text: function () { return 'Deixa a troca de delay suave. No OBS: <b>Configurações → Saída → Intervalo de quadro-chave: 2</b>. Ou feche o OBS e use <b>Configurar o OBS pra mim</b>.'; },
      done: function (o) { return o.keyintOk; }, wait: 'Esperando o OBS…', ok: 'Quadro-chave certo!' },
    { nav: 'plataformas', navLabel: 'Plataformas', target: '#platList', title: 'Onde a live vai passar',
      text: function () { return 'A <b>Twitch</b> já está pronta, usando a chave do OBS. Quer transmitir também na Kick, no YouTube ou em outro lugar?'; },
      choices: [['Só a Twitch', 'next'], ['Também em outras', 'others']] },
    { nav: 'conectar', navLabel: 'Conectar ao OBS', target: '#dockStep', title: 'Painel dentro do OBS',
      text: function () { return 'Opcional: no OBS, em <b>Docks → Docks personalizados de navegador</b>, crie o dock <b>TapaDelay</b> com esta URL. Aí você controla o delay sem sair do OBS.'; },
      optional: true }
  ];
  var T = { on: false, i: 0, phase: '', completing: false, key: '', others: false };

  function curPage() { var a = $('.page.active'); return a ? a.getAttribute('data-page') : ''; }
  function saveStep(i, done) { var b = { step: i }; if (done != null) b.done = done; post('/api/tutorial', b); if (S) S.tutorial = { step: i, done: !!done }; }

  function tourStart(i) {
    if (isDock) return;
    $('#welcome').classList.remove('show');
    T.on = true; T.completing = false; T.others = false; T.key = '';
    $('#tour').classList.add('show');
    tourGo(i);
    requestAnimationFrame(tourLoop);
  }
  function tourStop() {
    T.on = false;
    $('#tour').classList.remove('show');
    renderFirstSteps();
  }
  function tourGo(i) {
    if (i > TOTAL) { tourFinish(); return; }
    T.i = i; T.completing = false; T.others = false;
    saveStep(i);
    var s = TOUR[i];
    T.phase = s.nav && curPage() !== s.nav ? 'nav' : 'target';
    if (T.phase === 'target') revealTarget();
    renderTip(true);
  }
  function revealTarget() {
    var el = $(TOUR[T.i].target);
    if (el) {
      var r = el.getBoundingClientRect();
      if (r.top < 60 || r.bottom > window.innerHeight - 20) el.scrollIntoView({ block: r.height > window.innerHeight * .6 ? 'start' : 'center', behavior: 'smooth' });
    }
  }
  function tourPageShown(name) {
    if (!T.on || T.phase !== 'nav') return;
    if (TOUR[T.i].nav === name) {
      T.phase = 'target';
      setTimeout(function () { revealTarget(); renderTip(true); }, 320);
    }
  }
  function tourNext() { tourGo(T.i + 1); }

  function renderTip(enter) {
    var s = TOUR[T.i], o = (S && S.obs) || {};
    setText($('#ttStep'), 'Passo ' + T.i + ' de ' + TOTAL + (s.optional ? ' · opcional' : ''));
    $('#ttBar').style.width = ((T.i - 1) / TOTAL * 100) + '%';
    var acts = $('#ttActions');
    acts.innerHTML = '';
    $('#ttDone').classList.remove('show');
    if (T.phase === 'nav') {
      setText($('#ttTitle'), s.title);
      $('#ttText').innerHTML = 'Clique em <b>' + s.navLabel + '</b>, aqui no menu.';
      $('#ttWait').classList.remove('show');
    } else {
      setText($('#ttTitle'), s.title);
      $('#ttText').innerHTML = T.others ? 'Ative a plataforma, cole o servidor e a chave e clique em <b>Salvar</b>. Quando terminar, clique em Continuar.' : s.text(o);
      var waiting = !!s.done && !(o && s.done(o));
      $('#ttWait').classList.toggle('show', waiting);
      setText($('#ttWaitText'), s.wait || '');
      if (s.choices && !T.others) s.choices.forEach(function (c, k) { addAct(c[0], k === 0 ? 'primary' : '', function () { if (c[1] === 'next') tourNext(); else { T.others = true; renderTip(false); } }); });
      else if (s.done) addAct(o.found ? 'Pular este passo' : 'Já fiz', 'ghost sm', tourNext);
      else addAct('Continuar', 'primary', tourNext);
      if (s.optional) addAct('Pular', 'ghost sm', tourNext);
    }
    if (enter) { var tip = $('#tourTip'); tip.classList.remove('enter'); void tip.offsetWidth; tip.classList.add('enter'); }
    T.key = '';
  }
  function addAct(label, cls, fn) {
    var b = document.createElement('button');
    b.className = 'btn sm ' + cls;
    b.textContent = label;
    b.addEventListener('click', fn);
    $('#ttActions').appendChild(b);
  }

  // o holofote acompanha o elemento (rola, anima, muda de tamanho)
  function tourLoop() {
    if (!T.on) return;
    tourLayout();
    requestAnimationFrame(tourLoop);
  }
  function tourLayout() {
    var tour = $('#tour'), spot = $('#tourSpot'), tip = $('#tourTip'), block = $('#tourBlock');
    if (isDock) { tour.classList.remove('show'); return; }
    tour.classList.add('show');
    var s = TOUR[T.i];
    var el = T.phase === 'nav' ? $('.nav-item[data-page="' + s.nav + '"]') : $(s.target);
    var vw = window.innerWidth, vh = window.innerHeight, pad = 8;
    var x, y, w, h, center = false;
    if (el && el.offsetParent) {
      var r = el.getBoundingClientRect();
      x = r.left - pad; y = Math.max(8, r.top - pad); w = r.width + pad * 2;
      h = Math.min(r.bottom + pad, vh - 8) - y;
      if (h < 30) center = true;
    } else center = true;
    if (center) { x = vw / 2; y = vh / 2; w = 0; h = 0; }
    var tw = tip.offsetWidth, th = tip.offsetHeight, tx, ty;
    if (center) { tx = (vw - tw) / 2; ty = (vh - th) / 2; }
    else if (x + w + 16 + tw < vw - 12) { tx = x + w + 16; ty = Math.min(Math.max(12, y), vh - th - 12); }
    else if (y + h + 14 + th < vh - 12) { ty = y + h + 14; tx = Math.min(Math.max(12, x), vw - tw - 12); }
    else if (y - 14 - th > 12) { ty = y - 14 - th; tx = Math.min(Math.max(12, x), vw - tw - 12); }
    else { tx = vw - tw - 18; ty = vh - th - 18; }
    var key = [x, y, w, h, tx, ty].map(Math.round).join(',');
    if (key === T.key) return;
    T.key = key;
    spot.classList.toggle('center', center);
    spot.style.left = x + 'px'; spot.style.top = y + 'px'; spot.style.width = w + 'px'; spot.style.height = h + 'px';
    tip.style.left = tx + 'px'; tip.style.top = ty + 'px';
    // bloqueia cliques fora do destaque (o buraco deixa clicar no que importa)
    var x2 = x + w, y2 = y + h;
    block.style.clipPath = center ? 'none' : 'polygon(0 0, 0 100%, ' + x + 'px 100%, ' + x + 'px ' + y + 'px, ' + x2 + 'px ' + y + 'px, ' + x2 + 'px ' + y2 + 'px, ' + x + 'px ' + y2 + 'px, ' + x + 'px 100%, 100% 100%, 100% 0)';
  }

  function tourOnState(st, first) {
    renderFirstSteps();
    if (first && st.tutorial && !st.tutorial.done && st.tutorial.step === 0 && !isDock) setTimeout(function () { $('#welcome').classList.add('show'); }, 500);
    if (!T.on || T.phase !== 'target' || T.completing) return;
    var s = TOUR[T.i];
    if (!s.done) return;
    if (s.done(st.obs || {})) {
      T.completing = true;
      $('#ttWait').classList.remove('show');
      setText($('#ttDoneText'), s.ok);
      $('#ttDone').classList.add('show');
      $('#ttBar').style.width = (T.i / TOTAL * 100) + '%';
      setTimeout(function () { if (T.on && T.completing) tourNext(); }, 1300);
    } else if (T.i === 1 || T.i === 2 || T.i === 3) {
      // o texto muda se o OBS abrir/fechar
      var t = s.text(st.obs || {});
      if ($('#ttText').innerHTML !== t && !T.others) $('#ttText').innerHTML = t;
    }
  }

  function tourFinish() {
    T.on = false;
    $('#tour').classList.remove('show');
    saveStep(TOTAL + 1);
    $('#fAutostart').checked = !!(S && S.autostart);
    $('#finale').classList.add('show');
    showPage('painel');
    confetti();
  }
  $('#fDone').addEventListener('click', function () {
    var a = $('#fAutostart').checked;
    if (S && a !== !!S.autostart) post('/api/settings', { autostart: a });
    saveStep(TOTAL + 1, true);
    $('#finale').classList.remove('show');
    renderFirstSteps();
  });

  function renderFirstSteps() {
    var tu = S && S.tutorial, card = $('#firstSteps');
    var show = tu && !tu.done && !T.on && tu.step >= 1 && !$('#welcome').classList.contains('show') && !$('#finale').classList.contains('show');
    card.style.display = show ? '' : 'none';
    $('.side').classList.toggle('has-fs', !!show);
    if (!show) return;
    var doneN = Math.min(TOTAL, Math.max(0, tu.step - 1));
    setText($('#fsCount'), doneN + '/' + TOTAL);
    $('#fsBar').style.width = (doneN / TOTAL * 100) + '%';
  }
  $('#firstSteps').addEventListener('click', function () { tourStart(Math.max(1, Math.min(TOTAL, S.tutorial.step))); });
  $('#wStart').addEventListener('click', function () { tourStart(1); });
  $('#wSkip').addEventListener('click', function () { $('#welcome').classList.remove('show'); saveStep(1); setTimeout(renderFirstSteps, 50); });
  $('#ttClose').addEventListener('click', tourStop);
  $('#tourAgain').addEventListener('click', function () {
    post('/api/tutorial', { reset: true });
    if (S) S.tutorial = { step: 0, done: false };
    showPage('painel');
    $('#welcome').classList.add('show');
    renderFirstSteps();
  });
  document.addEventListener('keydown', function (e) {
    if (e.key !== 'Escape') return;
    if (T.on) tourStop();
    else if ($('#welcome').classList.contains('show')) $('#wSkip').click();
  });

  // confete lavanda no fim
  function confetti() {
    var c = $('#confetti'), ctx = c.getContext('2d');
    var W = c.width = window.innerWidth, H = c.height = window.innerHeight;
    var cols = ['#899BFD', '#B3BEFF', '#6F7FE6', '#E3E7FF', '#A8B5FF', '#F2555F'];
    var ps = [];
    for (var k = 0; k < 160; k++) {
      ps.push({ x: W / 2 + (Math.random() - .5) * 120, y: H * .42, vx: (Math.random() - .5) * 14, vy: -Math.random() * 15 - 4,
        s: 5 + Math.random() * 6, r: Math.random() * 6, vr: (Math.random() - .5) * .35, c: cols[k % cols.length] });
    }
    var t0 = performance.now();
    (function frame(now) {
      var t = now - t0;
      ctx.clearRect(0, 0, W, H);
      ps.forEach(function (p) {
        p.vy += .38; p.vx *= .99; p.x += p.vx; p.y += p.vy; p.r += p.vr;
        ctx.save(); ctx.translate(p.x, p.y); ctx.rotate(p.r);
        ctx.globalAlpha = Math.max(0, 1 - t / 2800);
        ctx.fillStyle = p.c; ctx.fillRect(-p.s / 2, -p.s / 4, p.s, p.s / 2);
        ctx.restore();
      });
      if (t < 2900) requestAnimationFrame(frame); else ctx.clearRect(0, 0, W, H);
    })(t0);
  }

  // ---------- Estado ----------
  function onState(st) {
    var first = !S;
    S = st;
    $('#offline').classList.remove('show');
    $$('[data-version]').forEach(function (e) { setText(e, st.v); });
    setText($('#obsServer'), st.obsServer);
    setText($('#dockUrl'), st.dockUrl);
    if (first) {
      selected = st.selected;
      lastNotice = st.notices.length ? st.notices[st.notices.length - 1].id : 0;
      renderSettings(true);
    } else st.notices.forEach(function (n) { if (n.id > lastNotice) { lastNotice = n.id; toast(n.kind, n.text); } });
    renderPresets(st.presets);
    syncAiring(st);
    renderHero();
    renderDests();
    renderControls();
    renderUpdate();
    renderObs(st);
    renderRestore(st);
    tourOnState(st, first);
    if (!(st.input.state === 'live' || st.input.state === 'draining')) $('#closeModal').classList.remove('show');
  }

  function connect() {
    var es;
    try { es = new EventSource('/api/events'); }
    catch (x) { setTimeout(connect, 1500); return; }
    es.onmessage = function (e) { try { onState(JSON.parse(e.data)); } catch (x) { } };
    es.onerror = function () { es.close(); $('#offline').classList.add('show'); setTimeout(connect, 1500); };
  }

  window.addEventListener('resize', applyDock);
  applyDock();
  connect();
})();
