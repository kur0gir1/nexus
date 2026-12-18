// Regenerate from the repository root after editing Nexus.svg:
// npm install --prefix artifacts/icon-tools --no-save --no-package-lock --ignore-scripts @resvg/resvg-js@2.6.2
// node scripts/icons.cjs
const { readFileSync, writeFileSync } = require('node:fs');
const { join } = require('node:path');
const { Resvg } = require('../artifacts/icon-tools/node_modules/@resvg/resvg-js');

const assets = join(__dirname, '../src/Nexus.App/Assets');
const svg = readFileSync(join(assets, 'Nexus.svg'));
const render = width => new Resvg(svg, { fitTo: { mode: 'width', value: width } }).render().asPng();
const sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
const frames = sizes.map(render);

// ICONDIR followed by one ICONDIRENTRY per PNG. A zero dimension encodes 256.
const header = Buffer.alloc(6 + sizes.length * 16);
header.writeUInt16LE(1, 2);
header.writeUInt16LE(sizes.length, 4);
let offset = header.length;
frames.forEach((frame, i) => {
    const entry = 6 + i * 16;
    header[entry] = header[entry + 1] = sizes[i] % 256;
    header.writeUInt16LE(1, entry + 4);
    header.writeUInt16LE(32, entry + 6);
    header.writeUInt32LE(frame.length, entry + 8);
    header.writeUInt32LE(offset, entry + 12);
    offset += frame.length;
});

writeFileSync(join(assets, 'Nexus.ico'), Buffer.concat([header, ...frames]));
writeFileSync(join(assets, 'Nexus.png'), render(128));
