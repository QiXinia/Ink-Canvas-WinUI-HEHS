import sources from './sources.json' with { type: 'json' };
import { publishedPaths } from '../office-published/paths.mjs';
export { digest, json } from '../office-published/paths.mjs';

export const paths = publishedPaths('validation', import.meta.url, sources);
export const { candidates, catalogs, languages, accessDenied, restricted, plan, directory, lock, local, occupied, pins } = paths;
