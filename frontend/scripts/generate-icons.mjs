// Gera os PNGs de instalação (iPhone/Android) a partir de public/icons/favicon.svg.
// Uso: npm run icons
import { readFileSync, writeFileSync } from 'node:fs';
import { Resvg } from '@resvg/resvg-js';

const dir = new URL('../public/icons/', import.meta.url);
const svg = readFileSync(new URL('favicon.svg', dir), 'utf8');
// Versão "maskable": fundo cheio e o desenho com margem, para o Android poder recortar em círculo.
const maskable = svg
  .replace('viewBox="0 0 512 512"', 'viewBox="-64 -64 640 640"')
  .replace('<rect width="512" height="512" rx="112" fill="#0b0d12"/>', '<rect x="-64" y="-64" width="640" height="640" fill="#0b0d12"/>');
// iPhone não aceita transparência no ícone: fundo cheio, sem cantos (o iOS arredonda).
const apple = svg.replace('rx="112" ', '');

const render = (source, size, file) => {
  const png = new Resvg(source, { fitTo: { mode: 'width', value: size } }).render().asPng();
  writeFileSync(new URL(file, dir), png);
  console.log(`${file} (${size}px)`);
};

render(svg, 192, 'icon-192.png');
render(svg, 512, 'icon-512.png');
render(maskable, 512, 'icon-maskable-512.png');
render(apple, 180, 'apple-touch-icon.png');
