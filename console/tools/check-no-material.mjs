#!/usr/bin/env node
// Fails when @angular/material comes back (#111): the host lists it, or the built @juice-js/notifications-admin lists or imports it.
// Usage (after npm run build:lib): node tools/check-no-material.mjs. Exit 0: clean; 1: violations (printed); 2: the library is not built.
import { existsSync, readdirSync, readFileSync } from 'node:fs';

const MATERIAL = /^@angular\/material(\/|$)/;
const DIST = 'dist/juice-js/notifications-admin';
const fields = ['dependencies', 'devDependencies', 'peerDependencies', 'optionalDependencies'];
const listed = (file, json) => fields.flatMap(f => Object.keys(json[f] ?? {}).filter(n => MATERIAL.test(n)).map(n => `${file}: ${f} lists ${n}`));

if (!existsSync(`${DIST}/fesm2022`)) { console.error(`check-no-material: ${DIST} is not built (npm run build:lib)`); process.exit(2); }
const problems = [
  ...listed('package.json', JSON.parse(readFileSync('package.json', 'utf8'))),
  ...listed(`${DIST}/package.json`, JSON.parse(readFileSync(`${DIST}/package.json`, 'utf8'))),
];
for (const f of readdirSync(`${DIST}/fesm2022`).filter(f => f.endsWith('.mjs'))) {
  const source = readFileSync(`${DIST}/fesm2022/${f}`, 'utf8');
  for (const [, , spec] of source.matchAll(/(?:\bfrom\s*|\bimport\s*\(\s*|\bimport\s+)(['"])([^'"\n]+)\1/g)) {
    if (MATERIAL.test(spec)) problems.push(`${DIST}/fesm2022/${f}: imports ${spec}`);
  }
}
if (problems.length) { console.error(`check-no-material: ${problems.length} violation(s)`); for (const p of problems) console.error(`  ${p}`); process.exit(1); }
console.log('check-no-material: clean');
