import { checkedInputs as read } from '../office-published/cache.mjs';
import { paths } from './paths.mjs';

export function checkedInputs() { return read(paths); }
