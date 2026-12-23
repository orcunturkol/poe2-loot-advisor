// PoE2 Loot Advisor logo: a cut gem (the loot) under a magnifier (the advice) on a dark badge.
// Code-drawn pixel art. Light from the top left. Colours match the overlay card (#0C0907, #D9A441).
import { Pix, savePng } from 'file:///C:/Users/ofturkol/.claude/skills/pixel-creator/scripts/pix.mjs';

const INK = '#140c08';
const BG = '#1e1611';
const GOLD = ['#9a6a24', '#d9a441'];                               // frame: shade side, light side
const GEM = ['#5a1420', '#a3242b', '#e0482f', '#ff9a52', '#ffd9a0']; // dark to light, warm red-orange
const STEEL = ['#4a4f5c', '#8a90a0', '#c9ced8'];
const GLASS = '#33505f';
const WOOD = ['#3b2212', '#7a4a24'];

function badge(n) {
  const p = new Pix(n, n), r = n >= 32 ? 4 : 2;
  const inside = (x, y) => {
    if (x < 0 || y < 0 || x >= n || y >= n) return false;
    const cx = Math.min(Math.max(x, r), n - 1 - r), cy = Math.min(Math.max(y, r), n - 1 - r);
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r + 0.5;
  };
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) {
    if (!inside(x, y)) continue;
    const edge = !inside(x - 1, y) || !inside(x + 1, y) || !inside(x, y - 1) || !inside(x, y + 1);
    p.px(x, y, edge ? (x + y < n ? GOLD[1] : GOLD[0]) : BG);
  }
  return p;
}

// rows: [y, x0, x1]. The crown rows come first, then the girdle, then the pavilion.
function gem(p, rows, crownRows) {
  rows.forEach(([y, x0, x1], i) => {
    const w = x1 - x0 + 1;
    for (let x = x0; x <= x1; x++) {
      const f = (x - x0) / w;
      let c;
      if (i < crownRows) c = f < 0.3 ? GEM[4] : f < 0.7 ? GEM[3] : GEM[2];
      else c = f < 0.34 ? GEM[2] : f < 0.67 ? GEM[1] : GEM[0];
      p.px(x, y, c);
    }
  });
}

function magnifier(p, cx, cy, r, thick, handle, hw) {
  for (let y = Math.floor(cy - r - 1); y <= cy + r + 1; y++) for (let x = Math.floor(cx - r - 1); x <= cx + r + 1; x++) {
    const dx = x + 0.5 - cx, dy = y + 0.5 - cy, d = Math.hypot(dx, dy);
    if (d <= r - thick) {
      // through the glass the gem looks brighter; empty glass gets a blue tint
      const under = p.hexAt(x, y);
      const i = GEM.indexOf(under);
      p.px(x, y, i >= 0 ? GEM[Math.min(4, i + 1)] : GLASS);
    } else if (d <= r) p.px(x, y, dx + dy < -1.5 ? STEEL[2] : dx + dy > 1.5 ? STEEL[0] : STEEL[1]);
  }
  const s = Math.floor(r * 0.71 + 0.5);
  for (let i = 0; i < handle; i++) for (let j = 0; j < hw; j++) {
    const x = Math.floor(cx) + s + i, y = Math.floor(cy) + s + i + j;
    p.px(x, y, j === 0 ? WOOD[1] : WOOD[0]);
    p.px(x + 1, y, WOOD[0]);
  }
}

function logo32() {
  const art = new Pix(32, 32);
  gem(art, [[5, 8, 17], [6, 7, 18], [7, 6, 19], [8, 5, 20], [9, 5, 20],
            [10, 6, 19], [11, 7, 18], [12, 8, 17], [13, 9, 16], [14, 10, 15], [15, 11, 14], [16, 12, 13]], 3);
  magnifier(art, 16.5, 14.5, 5.5, 2, 9, 2);
  art.outline(INK);
  // glints after the outline
  art.px(8, 6, '#fff3dc'); 
  const p = badge(32);
  p.blit(art, 0, 0);
  return p;
}

function logo16() {
  const art = new Pix(16, 16);
  gem(art, [[3, 5, 8], [4, 4, 9], [5, 3, 10], [6, 4, 9], [7, 5, 8], [8, 6, 7]], 2);
  magnifier(art, 8.5, 8, 3.5, 1, 4, 2);
  art.outline(INK);
  art.px(5, 4, '#fff3dc');
  const p = badge(16);
  p.blit(art, 0, 0);
  return p;
}

const a = logo32(), b = logo16();
savePng('logo_32.png', a, { preview: 8 });
savePng('logo_16.png', b, { preview: 12 });
console.log(a.colors().length, 'colours (32)', b.colors().length, 'colours (16)');

// Windows icon: PNG entries, each enlarged by a whole number (nearest neighbour), never by a fraction.
import { writeFileSync } from 'node:fs';
import { upscale, writePng } from 'file:///C:/Users/ofturkol/.claude/skills/pixel-creator/scripts/pix.mjs';
// 16 and 48 come from the 16 px art, 32 to 256 from the 32 px art.
const icons = [[b, 1], [a, 1], [b, 3], [a, 2], [a, 4], [a, 8]].map(([p, k]) => upscale(p, k));
const pngs = icons.map((p) => writePng(p));
const head = Buffer.alloc(6 + 16 * pngs.length);
head.writeUInt16LE(0, 0); head.writeUInt16LE(1, 2); head.writeUInt16LE(pngs.length, 4);
let offset = head.length;
icons.forEach((p, i) => {
  const o = 6 + 16 * i;
  head.writeUInt8(p.w >= 256 ? 0 : p.w, o); head.writeUInt8(p.h >= 256 ? 0 : p.h, o + 1);
  head.writeUInt16LE(1, o + 4); head.writeUInt16LE(32, o + 6);
  head.writeUInt32LE(pngs[i].length, o + 8); head.writeUInt32LE(offset, o + 12);
  offset += pngs[i].length;
});
writeFileSync('app.ico', Buffer.concat([head, ...pngs]));
console.log('app.ico sizes:', icons.map((p) => p.w).join(', '));

// Setup splash for Velopack: the logo at 8x (256 px), on a transparent background.
writeFileSync('splash.png', writePng(upscale(a, 8)));
