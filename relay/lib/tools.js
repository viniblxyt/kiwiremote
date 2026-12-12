// Ferramentas que a IA enxerga. O servidor valida o básico e repassa para o aparelho escolhido.
const device = {
  type: 'string',
  description: 'Which device to control: its name or id from list_devices. Leave empty to use the device this MCP address belongs to.',
};
const num = (d) => ({ type: 'number', description: d });
const shot = {
  type: 'boolean',
  description: 'Return a fresh screenshot right after the action (saves a separate screenshot call).',
};

export const COLOR_NAMES = {
  yellow: '#FFC61A', amarelo: '#FFC61A', orange: '#FF8A1A', laranja: '#FF8A1A', red: '#F2484B', vermelho: '#F2484B',
  pink: '#FF5FA2', rosa: '#FF5FA2', purple: '#9B6CFF', roxo: '#9B6CFF', blue: '#3D8BFF', azul: '#3D8BFF',
  cyan: '#22C7E0', ciano: '#22C7E0', teal: '#14B8A6', green: '#2EBD6B', verde: '#2EBD6B', lime: '#9BD31C',
  white: '#F5F5F7', branco: '#F5F5F7', black: '#2A2A33', preto: '#2A2A33', brown: '#A0673C', marrom: '#A0673C',
  coral: '#FF7A59', gold: '#E8B10C', dourado: '#E8B10C',
};
export const DEFAULT_COLOR = '#FFC61A';

export const INSTRUCTIONS = `KiwiRemote MCP: remote control of the user's OWN Android phone and/or Windows PC, which they paired with the KiwiRemote app. Everything you do happens for real on their device, and they watch it: a visible pointer in your color moves to where you act, a banner says who is controlling, and they can press Stop at any time.

Start: call set_identity once with your name (for example "Claude") and a color, so the user sees who is controlling. Without it the banner says "A IA está controlando seu dispositivo" in yellow.

How to work fast:
1. list_devices shows which devices are online (this address's device plus the ones the user linked).
2. screenshot to see the screen. On Android, get_ui lists the on-screen elements with text and tap coordinates, which is more precise than guessing from the image.
3. Act with tap, swipe, scroll, type_text, press_key, open_app, open_url. Pass "screenshot": true on an action to get the new screen in the same call.
4. Use batch to run several steps in one call (for example tap a field, type, press enter, wait, then return a screenshot). Use wait_for to wait until a text appears instead of guessing delays.

Coordinates: always in the pixels of the screenshot image (x to the right, y down, 0,0 is the top-left corner). The image keeps the same size between calls, and the device converts to its real screen. get_ui returns bounds in the same space.

Your pointer, the banner at the top and the round yellow star bubble are drawn by KiwiRemote and also appear in screenshots. Touches pass through the pointer and the banner; do not tap or drag the star bubble.
Android: press_key accepts back, home, recents, notifications, quick_settings, lock, power_dialog, enter. type_text writes into the focused text field (tap it first). mouse_move only moves your visible pointer (to show the user something) without tapping.
Windows: press_key accepts names and combinations like enter, esc, tab, win, ctrl+c, ctrl+v, alt+tab, alt+f4, win+d, f5, up, down, pageup. type_text types into the focused window. open_app runs a program, file or URL (for example notepad, calc, chrome).

Be careful: ask the user before deleting things, sending messages, buying, changing passwords or other actions that cannot be undone. Never type passwords or codes the user did not give you for that purpose. If a device is offline, ask the user to open KiwiRemote and turn it on. Talk to the user in their own language (often Portuguese).`;

const ACTIONS = ['tap', 'swipe', 'scroll', 'type_text', 'press_key', 'open_app', 'open_url', 'wait', 'wait_for', 'mouse_move', 'clipboard_set'];
export const BATCH_ACTIONS = new Set(ACTIONS);

export const TOOLS = [
  {
    name: 'set_identity',
    title: 'Set your name and color',
    description: 'Choose the name and color the user sees while you control their devices (on the pointer and on the "X is controlling your device" banner). Call it once at the start. color: a hex like #3D8BFF or a name: yellow, orange, red, pink, purple, blue, cyan, teal, green, lime, white, black, brown, coral, gold. Empty name and color go back to the default ("A IA", yellow).',
    inputSchema: {
      type: 'object',
      properties: {
        name: { type: 'string', maxLength: 24, description: 'Your name, for example Claude.' },
        color: { type: 'string', description: 'Hex color (#RRGGBB) or a color name.' },
      },
    },
    local: true,
  },
  {
    name: 'list_devices',
    title: 'List devices',
    description: 'List the devices this address can control: the device of this address and the devices the user linked to it, with name, id, platform (android or windows), whether it is online now and its screenshot size.',
    inputSchema: { type: 'object', properties: {} },
    annotations: { readOnlyHint: true },
    local: true,
  },
  {
    name: 'screenshot',
    title: 'See the screen',
    description: 'Take a screenshot of the device screen. Returns a JPEG image; its pixel size is the coordinate space for every other tool. Optional max_side and quality return a smaller, faster image; then the text says the scale to use for coordinates.',
    inputSchema: {
      type: 'object',
      properties: {
        device,
        max_side: { type: 'number', minimum: 320, maximum: 1280, description: 'Optional: longest side of the returned image in pixels (default 1280).' },
        quality: { type: 'number', minimum: 20, maximum: 90, description: 'Optional: JPEG quality 20-90 (default 60).' },
      },
    },
    annotations: { readOnlyHint: true },
  },
  {
    name: 'get_ui',
    title: 'Read screen elements',
    description: 'Android: list the visible on-screen elements (text, description, type, id, whether clickable or editable, and bounds/center in screenshot coordinates), plus the app in front. Windows: list the open windows, which one is focused, and the named elements (buttons, fields, texts) of the focused window with their centers.',
    inputSchema: { type: 'object', properties: { device } },
    annotations: { readOnlyHint: true },
  },
  {
    name: 'device_info',
    title: 'Device info',
    description: 'Name, platform, screen size, screenshot size, app or window in front, battery (Android) and KiwiRemote version.',
    inputSchema: { type: 'object', properties: { device } },
    annotations: { readOnlyHint: true },
  },
  {
    name: 'tap',
    title: 'Tap / click',
    description: 'Tap (Android) or click (Windows) at x,y in screenshot coordinates. You can instead pass "text" to tap the visible element whose text or description contains it (Windows: in the focused window). Options: long_press (hold ~0.8 s), double (double tap/click), button (Windows: left, right or middle).',
    inputSchema: {
      type: 'object',
      properties: {
        device,
        x: num('X in screenshot pixels.'),
        y: num('Y in screenshot pixels.'),
        text: { type: 'string', description: 'Tap the element whose text or description contains this (case-insensitive) instead of x,y. Windows: only in the focused window.' },
        long_press: { type: 'boolean', description: 'Hold for about 0.8 s.' },
        double: { type: 'boolean', description: 'Double tap / double click.' },
        button: { type: 'string', enum: ['left', 'right', 'middle'], description: 'Windows only. Default left.' },
        screenshot: shot,
      },
    },
  },
  {
    name: 'swipe',
    title: 'Swipe / drag',
    description: 'Drag from (x1,y1) to (x2,y2) in screenshot coordinates. Android: a finger swipe. Windows: press the left mouse button, move, release.',
    inputSchema: {
      type: 'object',
      properties: {
        device,
        x1: num('Start X.'), y1: num('Start Y.'), x2: num('End X.'), y2: num('End Y.'),
        duration_ms: { type: 'integer', minimum: 50, maximum: 5000, description: 'How long the movement takes (default 350).' },
        screenshot: shot,
      },
      required: ['x1', 'y1', 'x2', 'y2'],
    },
  },
  {
    name: 'scroll',
    title: 'Scroll',
    description: 'Scroll the content under x,y (default: screen center). direction: up, down, left or right means where you want to move in the content (down = see what is below). amount: 1 to 10 (default 3).',
    inputSchema: {
      type: 'object',
      properties: {
        device,
        direction: { type: 'string', enum: ['up', 'down', 'left', 'right'] },
        amount: { type: 'integer', minimum: 1, maximum: 10 },
        x: num('Optional X.'), y: num('Optional Y.'),
        screenshot: shot,
      },
      required: ['direction'],
    },
  },
  {
    name: 'type_text',
    title: 'Type text',
    description: 'Type text into the focused field (Android: the focused text box; tap it first. Windows: the focused window). enter: press Enter after typing. replace: replace the field content instead of adding to it.',
    inputSchema: {
      type: 'object',
      properties: {
        device,
        text: { type: 'string', maxLength: 5000 },
        enter: { type: 'boolean' },
        replace: { type: 'boolean' },
        screenshot: shot,
      },
      required: ['text'],
    },
  },
  {
    name: 'press_key',
    title: 'Press a key',
    description: 'Android: back, home, recents, notifications, quick_settings, lock, power_dialog, enter. Windows: a key or combination such as enter, esc, tab, backspace, delete, win, ctrl+c, ctrl+v, ctrl+a, alt+tab, alt+f4, win+d, f5, up, down, left, right, pageup, pagedown, home, end.',
    inputSchema: { type: 'object', properties: { device, key: { type: 'string' }, screenshot: shot }, required: ['key'] },
  },
  {
    name: 'open_app',
    title: 'Open an app',
    description: 'Android: open an installed app by its name (as shown under the icon) or package name; use list_apps to see them. Windows: run a program, file or web address (for example notepad, calc, explorer, chrome, https://example.com).',
    inputSchema: { type: 'object', properties: { device, name: { type: 'string' }, screenshot: shot }, required: ['name'] },
  },
  {
    name: 'open_url',
    title: 'Open a web address',
    description: 'Open a web address (https://...) in the default browser, or a deep link such as tel:, mailto: or geo:.',
    inputSchema: { type: 'object', properties: { device, url: { type: 'string' }, screenshot: shot }, required: ['url'] },
  },
  {
    name: 'list_apps',
    title: 'List apps',
    description: 'Android: list the installed apps that have an icon (name and package). Windows: list the Start menu shortcuts.',
    inputSchema: { type: 'object', properties: { device } },
    annotations: { readOnlyHint: true },
  },
  {
    name: 'wait_for',
    title: 'Wait for text',
    description: 'Wait until a text appears on screen (Android: any element text/description; Windows: a window title or an element of the focused window), up to timeout seconds (default 10, max 25). Returns as soon as it appears. gone: true waits for the text to disappear instead.',
    inputSchema: {
      type: 'object',
      properties: {
        device,
        text: { type: 'string' },
        timeout: { type: 'number', minimum: 1, maximum: 25 },
        gone: { type: 'boolean' },
        screenshot: shot,
      },
      required: ['text'],
    },
  },
  {
    name: 'clipboard_set',
    title: 'Copy to clipboard',
    description: 'Put text on the device clipboard (then paste with a long press > Paste on Android, or ctrl+v on Windows). Faster than typing long text.',
    inputSchema: { type: 'object', properties: { device, text: { type: 'string', maxLength: 20000 } }, required: ['text'] },
  },
  {
    name: 'clipboard_get',
    title: 'Read clipboard',
    description: 'Read the text on the device clipboard. On Android this may be empty because Android limits clipboard access for apps in the background.',
    inputSchema: { type: 'object', properties: { device } },
    annotations: { readOnlyHint: true },
  },
  {
    name: 'mouse_move',
    title: 'Move the pointer',
    description: 'Move the pointer to x,y (screenshot coordinates) without clicking. Windows: moves the real mouse (for hover menus). Android: moves only your visible pointer, to show the user something.',
    inputSchema: { type: 'object', properties: { device, x: num('X.'), y: num('Y.') }, required: ['x', 'y'] },
  },
  {
    name: 'batch',
    title: 'Run several steps',
    description: `Run up to 20 steps in order on one device, in a single call. Each step is an object with "tool" (one of: ${ACTIONS.join(', ')}) and that tool's arguments, for example [{"tool":"tap","x":300,"y":200},{"tool":"type_text","text":"hello","enter":true},{"tool":"wait","seconds":1}]. Stops at the first step that fails. screenshot: true returns the screen at the end. The whole batch must finish in about 45 s.`,
    inputSchema: {
      type: 'object',
      properties: {
        device,
        actions: { type: 'array', maxItems: 20, items: { type: 'object' } },
        screenshot: shot,
      },
      required: ['actions'],
    },
  },
  {
    name: 'wait',
    title: 'Wait',
    description: 'Wait a number of seconds (0.5 to 10) for something to load, then continue.',
    inputSchema: { type: 'object', properties: { seconds: { type: 'number', minimum: 0.5, maximum: 10 } }, required: ['seconds'] },
    annotations: { readOnlyHint: true },
    local: true,
  },
];

// Ferramentas que só os apps KiwiRemote usam (a IA não vê): live_connect abre a ligação direta da tela ao vivo
// (mesmo Wi-Fi ou pela internet), trocando os endereços dos dois aparelhos pela ponte.
export const HIDDEN_TOOLS = new Set(['live_connect']);
export const TOOL_NAMES = new Set([...TOOLS.map((t) => t.name), ...HIDDEN_TOOLS]);
export const LOCAL_TOOLS = new Set(TOOLS.filter((t) => t.local).map((t) => t.name));
export const PUBLIC_TOOLS = TOOLS.map(({ local, ...t }) => t);

export function normColor(c) {
  if (typeof c !== 'string') return null;
  const s = c.trim().toLowerCase();
  if (COLOR_NAMES[s]) return COLOR_NAMES[s];
  const m = s.match(/^#?([0-9a-f]{6})$/) || s.match(/^#?([0-9a-f]{3})$/);
  if (!m) return null;
  const h = m[1].length === 3 ? m[1].split('').map((x) => x + x).join('') : m[1];
  return '#' + h.toUpperCase();
}
