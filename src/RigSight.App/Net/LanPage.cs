// 同じ LAN から見る画面の HTML(1 ファイルで完結。外の資源を読まない・差し込む値は無い)。
// 1 秒ごとに相対の api/now を取りに行き、値は textContent で入れる(機種名に HTML が混ざっても解釈させない)。取れなければ「接続が切れました」。
// ブラウザーで見る物なので、色は CSS の中に書く(WPF のスキンは使えない)。スマホの縦の画面で読める大きさ・暗い地。
namespace RigSight.App.Net;

internal static class LanPage
{
    public const string Html = """
<!doctype html>
<html lang="ja">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<meta name="referrer" content="no-referrer">
<meta name="color-scheme" content="dark">
<title>RigSight</title>
<style>
*{box-sizing:border-box}
html{-webkit-text-size-adjust:100%}
body{margin:0;background:#0f1216;color:#e8ebf0;font:16px/1.45 system-ui,-apple-system,"Segoe UI","Hiragino Sans","Yu Gothic UI",Meiryo,sans-serif}
main{max-width:600px;margin:0 auto;padding:16px 16px 32px}
header{display:flex;align-items:baseline;justify-content:space-between;gap:12px;margin:4px 0 14px}
h1{margin:0;font-size:20px;font-weight:700;letter-spacing:.02em}
#state{font-size:13px;color:#98a2b3;font-variant-numeric:tabular-nums;text-align:right}
#state.bad{color:#ff8f87;font-weight:600}
section{background:#181d24;border:1px solid #262e39;border-radius:12px;padding:12px 14px 14px;margin:0 0 12px}
h2{margin:0;font-size:14px;font-weight:700;color:#7fb4ff;letter-spacing:.04em}
.name{margin:2px 0 0;font-size:13px;color:#98a2b3;overflow-wrap:anywhere}
.grid{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:10px 14px;margin-top:10px}
.label{font-size:12px;color:#98a2b3}
.v{font-size:26px;font-weight:650;font-variant-numeric:tabular-nums;line-height:1.2}
.u{font-size:13px;color:#98a2b3;margin-left:4px}
.row{display:flex;justify-content:space-between;align-items:baseline;gap:12px;padding:8px 0;border-top:1px solid #262e39}
.row:first-of-type{border-top:0}
.row .rn{min-width:0;overflow-wrap:anywhere}
.row .rv{flex:none;text-align:right;font-variant-numeric:tabular-nums;font-weight:600}
.row .rv .u{margin-left:2px}
.sub{font-size:12px;color:#98a2b3;margin-top:2px}
.list{margin-top:6px}
footer{font-size:12px;color:#6f7a8a;margin-top:16px}
</style>
</head>
<body>
<main>
<header><h1>RigSight</h1><div id="state" role="status">読み込んでいます</div></header>
<div id="cards"></div>
<footer>同じネットワークの中から、今の値を読むだけの画面です。</footer>
</main>
<script>
"use strict";
const digits = { "°C": 1, "%": 1, "W": 1, "GB": 2, "ms": 1 };
const NONE = "—";
function el(tag, cls, text) {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text !== undefined && text !== null) e.textContent = String(text);
  return e;
}
function has(v) { return v && typeof v.value === "number" && isFinite(v.value); }
function num(v) { return has(v) ? v.value.toFixed(digits[v.unit] ?? 0) : NONE; }
function value(v, cls) {
  const box = el("span", cls);
  box.append(el("span", cls === "rv" ? null : "v", num(v)));
  if (has(v) && v.unit) box.append(el("span", "u", v.unit));
  return box;
}
function card(title, name, items) {
  const s = el("section");
  s.append(el("h2", null, title));
  if (name) s.append(el("div", "name", name));
  const g = el("div", "grid");
  for (const [label, v] of items) {
    const c = el("div");
    c.append(el("div", "label", label), value(v));
    g.append(c);
  }
  s.append(g);
  return s;
}
function list(title, rows) {
  const s = el("section");
  s.append(el("h2", null, title));
  const box = el("div", "list");
  for (const [name, sub, v] of rows) {
    const r = el("div", "row");
    const left = el("div", "rn", name);
    if (sub) left.append(el("div", "sub", sub));
    r.append(left, value(v, "rv"));
    box.append(r);
  }
  s.append(box);
  return s;
}
function render(d) {
  const out = [];
  const c = d.cpu || {}, g = d.gpu || {}, m = d.memory || {};
  out.push(card("CPU", c.name, [["温度", c.temperature], ["使用率", c.load], ["電力", c.power], ["クロック", c.clock]]));
  out.push(card("GPU", g.name, [["温度", g.temperature], ["使用率", g.load], ["電力", g.power], ["VRAM 使用量", g.vramUsed]]));
  if (d.fps) out.push(card("FPS", null, [["FPS", d.fps.current], ["下位 1%", d.fps.low1], ["フレーム時間", d.fps.frameTime]]));
  out.push(card("メモリ", null, [["使用量", m.used], ["空き", m.available], ["使用率", m.load]]));
  const drives = Array.isArray(d.drives) ? d.drives : [];
  if (drives.length) out.push(list("ストレージ", drives.map(x => [x.name, "使用領域 " + num(x.usedSpace) + (has(x.usedSpace) ? " %" : "") + (has(x.life) ? " ・ 残り寿命 " + num(x.life) + " %" : ""), x.temperature])));
  const fans = Array.isArray(d.fans) ? d.fans : [];
  if (fans.length) out.push(list("ファン", fans.map(x => [x.name, null, x.rpm])));
  document.getElementById("cards").replaceChildren(...out);
}
const state = document.getElementById("state");
async function tick() {
  try {
    const r = await fetch("api/now", { cache: "no-store", credentials: "omit" });
    if (!r.ok) throw new Error("status");
    const d = await r.json();
    render(d);
    const t = d.time ? new Date(d.time) : null;
    state.textContent = t && !isNaN(t) ? t.toLocaleTimeString("ja-JP", { hour12: false }) + " 更新" : "値を待っています";
    state.className = "";
  } catch (e) {
    state.textContent = "接続が切れました";
    state.className = "bad";
  } finally {
    setTimeout(tick, 1000);
  }
}
tick();
</script>
</body>
</html>
""";
}
