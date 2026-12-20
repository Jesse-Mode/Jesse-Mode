// The logo pictures of the Microsoft Store page. Usage: node tools/store-art.js  -> writes store/*.png (with the Edge that ships with Windows)
const fs = require('fs'), os = require('os'), path = require('path'), cp = require('child_process');
const store = path.join(__dirname, '..', 'store'), tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'art-'));
const J = 'M520 208H834Q856 208 852 230L768 630C742 762 610 880 440 880C310 880 236 800 236 692Q236 668 242 646Q248 625 268 625H444Q463 625 462 645C458 672 468 686 490 686C514 686 531 668 538 636L584 411H483Q461 411 465 390L498 234Q503 208 522 208Z';
// only the logo: the red J in the middle of a white picture, as big as it is in logo-1080.png
function svg(w, h) {
  const m = Math.min(w, h), k = m / 1080;
  return `<svg xmlns="http://www.w3.org/2000/svg" width="${w}" height="${h}" viewBox="0 0 ${w} ${h}" style="display:block"><defs>
<linearGradient id="r" gradientUnits="userSpaceOnUse" x1="480" y1="200" x2="700" y2="860"><stop offset="0" stop-color="#EC394A"/><stop offset=".55" stop-color="#D0283C"/><stop offset="1" stop-color="#C21E35"/></linearGradient></defs>
<rect width="${w}" height="${h}" fill="#fff"/><g transform="translate(${w / 2 - 544 * k} ${h / 2 - 544 * k}) scale(${k})"><path d="${J}" fill="url(#r)"/></g></svg>`;
}
const art = {
  'poster': [720, 1080, [1, 2], svg(720, 1080)],
  'super-hero': [1920, 1080, [1, 2], svg(1920, 1080)],
  'branded-key-art': [584, 800, [1], svg(584, 800)],
  'titled-hero': [1920, 1080, [1], svg(1920, 1080)],
};
const edge = ['C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Microsoft/Edge/Application/msedge.exe'].find(fs.existsSync);
let ps = 'Add-Type -AssemblyName System.Drawing;';
for (const n of Object.keys(art)) { const [w, h, scales, s] = art[n]; const f = path.join(tmp, n + '.html'); fs.writeFileSync(f, `<body style="margin:0">${s}</body>`);
  for (const k of scales) { const p = path.join(tmp, n + k + '.png');
    cp.execFileSync(edge, ['--headless=new', '--disable-gpu', '--hide-scrollbars', `--force-device-scale-factor=${k}`, `--user-data-dir=${path.join(tmp, 'p' + n + k)}`, `--window-size=${w + 100},${h + 200}`, `--screenshot=${p}`, 'file:///' + f.replace(/\\/g, '/')], { stdio: 'ignore', timeout: 40000 });
    ps += `$b=New-Object Drawing.Bitmap '${p}';$c=$b.Clone((New-Object Drawing.Rectangle 0,0,${w * k},${h * k}),'Format24bppRgb');$c.Save('${path.join(store, `${n}-${w * k}x${h * k}.png`)}',[Drawing.Imaging.ImageFormat]::Png);$c.Dispose();$b.Dispose();`; } }
// the small icons: the same picture as logo-300.png
for (const s of [150, 71]) ps += `$b=New-Object Drawing.Bitmap '${path.join(store, 'logo-2160.png')}';$c=New-Object Drawing.Bitmap ${s},${s};$g=[Drawing.Graphics]::FromImage($c);$g.InterpolationMode='HighQualityBicubic';$g.PixelOffsetMode='HighQuality';$g.SmoothingMode='AntiAlias';$g.DrawImage($b,(New-Object Drawing.Rectangle 0,0,${s},${s}));$g.Dispose();$c.Save('${path.join(store, `logo-${s}.png`)}',[Drawing.Imaging.ImageFormat]::Png);$c.Dispose();$b.Dispose();`;
cp.execFileSync('powershell', ['-NoProfile', '-Command', ps], { stdio: 'inherit' });
