/**
 * Loaded in the head of every page except the sign-in page (FR-145): applies the active palette.
 *
 * @module paletteBoot
 */

import { getApiKey } from './api.js';
import { applyActivePalette } from './paletteLoader.js';

applyActivePalette(window, getApiKey());
