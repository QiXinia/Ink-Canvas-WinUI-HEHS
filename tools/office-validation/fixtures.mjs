import { publishedCases } from '../office-published/fixtures.mjs';
import { paths } from './paths.mjs';

export function validationCases(verify = false) { return publishedCases(paths, verify); }
