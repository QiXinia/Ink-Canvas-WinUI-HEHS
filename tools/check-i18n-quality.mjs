#!/usr/bin/env node
// Translation quality gate for parity/i18n/catalog.
// Errors exit 1; warnings are printed but do not fail the build.
import fs from 'node:fs';
import path from 'node:path';
import process from 'node:process';

const root = path.resolve(import.meta.dirname, '..');
const catalogRoot = path.join(root, 'parity', 'i18n', 'catalog');
const baselineTag = 'en-US';
const cjkLocales = new Set(['zh-Hans', 'zh-Hant-HK', 'zh-Hant-TW', 'ja-JP', 'ko-KR']);
const cjkPattern = /[⺀-鿿豈-﫿぀-ヿ가-힯]/;
const allowedSame = new Set(['Q&A', 'PDF', 'OK', 'ID', 'AI', 'URL', 'HTTP', 'HTTPS', 'JSON', 'API', 'MCP', 'OCR', 'PPT', 'UInk', 'InkCast', 'Desmos', 'LaTeX', 'AppGallery', 'HarmonyOS', 'Windows', 'macOS', 'Linux']);

function readDir(tag) {
  const dir = path.join(catalogRoot, tag);
  if (!fs.existsSync(dir)) return null;
  const result = new Map();
  for (const file of fs.readdirSync(dir).filter(f => f.endsWith('.json')).sort()) {
    const values = JSON.parse(fs.readFileSync(path.join(dir, file), 'utf8'));
    for (const [key, value] of Object.entries(values)) result.set(key, { value, file });
  }
  return result;
}

const baseline = readDir(baselineTag);
if (!baseline) {
  console.error('quality: en-US catalog is missing');
  process.exit(1);
}

const placeholders = value => [...value.matchAll(/\{(\d+)\}/g)].map(m => m[1]).sort().join(',');
const errors = [];
const warnings = [];
const tags = fs.readdirSync(catalogRoot).filter(tag => fs.statSync(path.join(catalogRoot, tag)).isDirectory()).sort();

for (const tag of tags) {
  const catalog = readDir(tag);
  if (!catalog) continue;
  let same = 0;
  let comparable = 0;
  for (const [key, base] of baseline) {
    const item = catalog.get(key);
    if (!item) {
      errors.push(`${tag}: missing key ${key} (${base.file})`);
      continue;
    }
    if (!item.value.trim()) errors.push(`${tag}: empty value ${key} (${item.file})`);
    if (placeholders(base.value) !== placeholders(item.value)) {
      errors.push(`${tag}: placeholder mismatch ${key}: ${placeholders(base.value) || '-'} vs ${placeholders(item.value) || '-'}`);
    }
    const edge = value => `${value.startsWith(' ') ? 'L' : ''}${value.endsWith(' ') ? 'R' : ''}`;
    if (edge(base.value) !== edge(item.value)) {
      warnings.push(`${tag}: edge whitespace differs ${key} (${edge(base.value) || '-'} vs ${edge(item.value) || '-'})`);
    }
    if (tag !== baselineTag) {
      comparable++;
      if (base.value === item.value) same++;
      if (cjkPattern.test(item.value) && !cjkLocales.has(tag)) {
        warnings.push(`${tag}: CJK characters in ${key}`);
      }
    }
  }
  for (const key of catalog.keys()) {
    if (!baseline.has(key)) errors.push(`${tag}: extra key ${key}`);
  }
  if (tag !== baselineTag && comparable > 0) {
    const ratio = same / comparable;
    if (ratio > 0.1) warnings.push(`${tag}: ${(ratio * 100).toFixed(1)}% of values are identical to English (${same}/${comparable})`);
  }
}

for (const warning of [...new Set(warnings)].slice(0, 100)) console.warn(`quality warn: ${warning}`);
if (warnings.length > 100) console.warn(`quality warn: ... ${warnings.length - 100} more warnings`);
for (const error of errors) console.error(`quality error: ${error}`);
if (errors.length) {
  console.error(`check-i18n-quality: ${errors.length} errors, ${warnings.length} warnings`);
  process.exit(1);
}
console.log(`check-i18n-quality OK (${tags.length} locales, ${baseline.size} keys, ${warnings.length} warnings)`);
