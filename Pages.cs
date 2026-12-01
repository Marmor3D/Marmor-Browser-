namespace Marmor;

static class Pages
{
    /// <summary>Injected into every page: password capture + autofill helper. Top frame only.</summary>
    public const string PageScript = """
(() => {
  if (window.top !== window || window.__marmor) return;
  window.__marmor = true;
  const vis = el => !!(el && (el.offsetWidth || el.offsetHeight || el.getClientRects().length));
  const setVal = (el, v) => {
    const d = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value');
    el.focus(); d.set.call(el, v);
    el.dispatchEvent(new Event('input', { bubbles: true }));
    el.dispatchEvent(new Event('change', { bubbles: true }));
  };
  const pwFields = () => [...document.querySelectorAll('input[type=password]')].filter(vis);
  const userFor = pw => {
    const scope = pw.form || document;
    const ins = [...scope.querySelectorAll('input')].filter(i => /^(text|email|tel)$/i.test(i.type) && vis(i));
    let u = null;
    for (const i of ins) if (i.compareDocumentPosition(pw) & Node.DOCUMENT_POSITION_FOLLOWING) u = i;
    return u || ins[0] || null;
  };
  window.__marmorFill = (u, p) => {
    let tries = 0;
    const go = () => {
      const pws = pwFields();
      if (!pws.length) {
        const un = document.querySelector('input[autocomplete~=username],input[type=email]');
        if (un && vis(un) && !un.value && u) setVal(un, u);
        if (++tries < 20) setTimeout(go, 500);
        return;
      }
      const pw = pws[0];
      if (pw.value) return;
      const un = userFor(pw);
      if (un && u && !un.value) setVal(un, u);
      setVal(pw, p);
    };
    go();
  };
  let last = '';
  const grab = () => {
    const pw = pwFields().find(p => p.value);
    if (!pw) return;
    const un = userFor(pw);
    const msg = JSON.stringify({ t: 'cred', u: un ? un.value : '', p: pw.value });
    if (msg === last) return;
    last = msg;
    window.chrome.webview.postMessage(msg);
  };
  document.addEventListener('submit', grab, true);
  document.addEventListener('click', e => { if (e.target.closest && e.target.closest('button,input[type=submit],[role=button]')) grab(); }, true);
  document.addEventListener('keydown', e => { if (e.key === 'Enter' && e.target.type === 'password') grab(); }, true);
})();
""";

    public const string Start = """
<!doctype html><html><head><meta charset="utf-8"><title>New tab</title>
<style>
:root{color-scheme:dark}
*{box-sizing:border-box}
body{margin:0;height:100vh;display:grid;place-items:center;background:#0e0f12;color:#dcdee4;font:14px "Segoe UI",sans-serif;
  background-image:radial-gradient(circle at 50% -20%,rgba(255,138,61,.10),transparent 55%)}
.w{width:min(620px,90vw);text-align:center}
.logo{width:64px;height:64px;display:block;margin:0 auto 14px;filter:drop-shadow(0 6px 22px rgba(255,110,80,.35))}
h1{font:600 46px "Cascadia Mono",Consolas,monospace;letter-spacing:-3px;margin:0 0 24px;color:#ff8a3d}
h1 i{font-style:normal;color:#dcdee4}
input{width:100%;padding:14px 18px;border-radius:12px;border:1px solid #2a2c34;background:#16171c;color:inherit;font:15px "Segoe UI";outline:none}
input:focus{border-color:#ff8a3d;box-shadow:0 0 0 3px rgba(255,138,61,.12)}
.g{display:grid;grid-template-columns:repeat(4,1fr);gap:8px;margin-top:22px}
.g a{padding:10px 12px;border-radius:9px;background:#16171c;border:1px solid #1f2128;color:#b8bcc6;text-decoration:none;
  font-size:12px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;text-align:left}
.g a:hover{border-color:#ff8a3d;color:#fff}
.s{margin-top:28px;color:#5d616d;font:11.5px "Cascadia Mono",Consolas,monospace}
</style></head><body><div class="w">
<svg class="logo" viewBox="0 0 64 64" aria-hidden="true"><defs>
<linearGradient id="lg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#ff8a3d"/><stop offset="1" stop-color="#ff466e"/></linearGradient>
<mask id="cut"><rect width="64" height="64" fill="#fff"/><circle cx="37" cy="27" r="17" fill="#000"/></mask></defs>
<circle cx="32" cy="32" r="28" fill="url(#lg)" mask="url(#cut)"/></svg>
<h1>marmor<i>.</i></h1>
<form id="f"><input id="q" autofocus autocomplete="off" placeholder="Search or type a URL"></form>
<div class="g">{{tiles}}</div>
<div class="s">{{stats}}</div>
</div>
<script>
document.getElementById('f').onsubmit = e => { e.preventDefault(); const q = document.getElementById('q').value.trim(); if (q) chrome.webview.postMessage(JSON.stringify({ t: 'go', q })); };
</script></body></html>
""";
}
