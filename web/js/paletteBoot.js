/**
 * Loaded in the head of every page except the sign-in page (FR-145): applies the active palette.
 *
 * @module paletteBoot
 */

import { getApiKey } from './api.js';
import { applyActivePalette, watchPalette } from './paletteLoader.js';

applyActivePalette(window, getApiKey());
// A12.2: a change made elsewhere, or a file edited by hand, shows within about 10 s.
watchPalette(window, getApiKey);
