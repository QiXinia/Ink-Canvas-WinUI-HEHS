import { publishedCases } from '../office-published/fixtures.mjs';
import { paths } from './paths.mjs';

export function classroomCases(verify = false) { return publishedCases(paths, verify); }
