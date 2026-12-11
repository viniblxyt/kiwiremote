// Ferramentas que a IA enxerga. O servidor valida o básico e repassa para o aparelho escolhido.
const device = {
  type: 'string',
  description: 'Which device to control: its name or id from list_devices. Leave empty to use the device this MCP address belongs to.',
};
const num = (d) => ({ type: 'number', description: d });

export const INSTRUCTIONS = `KiwiRemote MCP: remote control of the user's OWN Android phone and/or Windows PC, which they paired with the KiwiRemote app. Everything you do happens for real on their device, and they can see it: a yellow star bubble glows while you act, and they can press Stop at any time.

How to work:
1. Call list_devices to see which devices are online (the device of this address plus any devices the user linked to it).
2. Call screenshot to see the screen. On Android, get_ui also lists the on-screen elements with their text and tap coordinates, which is more precise than guessing from the image.
3. Act with tap, swipe, scroll, type_text, press_key and open_app, then take a new screenshot to check the result before the next step.

Coordinates: always in the pixels of the screenshot image (x to the right, y down, 0,0 is the top-left corner). The image keeps the same size between calls, and the device converts to its real screen. get_ui returns bounds in the same space.

Android: press_key accepts back, home, recents, notifications, quick_settings, lock, power_dialog, enter. type_text writes into the focused text field (tap the field first). The circular yellow star bubble on the screen belongs to KiwiRemote: do not tap or drag it (tapping it opens the KiwiRemote app, holding it stops the connection).
Windows: press_key accepts names and combinations like enter, esc, tab, win, ctrl+c, ctrl+v, alt+tab, alt+f4, ctrl+shift+esc, f5, up, down, pageup. type_text types into the focused window. open_app runs a program, file or URL (for example notepad, calc, chrome, https://example.com).

Be careful: ask the user before deleting things, sending messages, buying, changing passwords or other actions that cannot be undone. Never type passwords or codes the user did not give you for that purpose. If a device is offline, ask the user to open KiwiRemote and turn it on. Talk to the user in their own language (often Portuguese).`;

export const TOOLS = [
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
    description: 'Take a screenshot of the device screen. Returns a JPEG image; its pixel size is the coordinate space for every other tool.',
    inputSchema: { type: 'object', properties: { device } },
    annotations: { readOnlyHint: true },
  },
  {
    name: 'get_ui',
    title: 'Read screen elements',
    description: 'Android: list the visible on-screen elements (text, description, type, id, whether clickable or editable, and bounds/center in screenshot coordinates), plus the app in front. Windows: list the open windows and which one is focused.',
    inputSchema: { type: 'object', properties: { device } },
    annotations: { readOnlyHint: true },
  },
  {
    name: 'tap',
    title: 'Tap / click',
    description: 'Tap (Android) or click (Windows) at x,y in screenshot coordinates. On Android you can instead pass "text" to tap the visible element whose text or description contains it. Options: long_press (Android, or right-click style hold), double (double tap/click), button (Windows: left, right or middle).',
    inputSchema: {
      type: 'object',
      properties: {
        device,
        x: num('X in screenshot pixels.'),
        y: num('Y in screenshot pixels.'),
        text: { type: 'string', description: 'Android only: tap the element whose text or description contains this (case-insensitive) instead of x,y.' },
        long_press: { type: 'boolean', description: 'Hold for about 0.8 s.' },
        double: { type: 'boolean', description: 'Double tap / double click.' },
        button: { type: 'string', enum: ['left', 'right', 'middle'], description: 'Windows only. Default left.' },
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
      },
      required: ['direction'],
    },
  },
  {
    name: 'type_text',
    title: 'Type text',
    description: 'Type text into the focused field (Android: the focused text box; tap it first. Windows: the focused window). enter: press Enter after typing. replace (Android): replace the field content instead of adding to it.',
    inputSchema: {
      type: 'object',
      properties: {
        device,
        text: { type: 'string', maxLength: 5000 },
        enter: { type: 'boolean' },
        replace: { type: 'boolean' },
      },
      required: ['text'],
    },
  },
  {
    name: 'press_key',
    title: 'Press a key',
    description: 'Android: back, home, recents, notifications, quick_settings, lock, power_dialog, enter. Windows: a key or combination such as enter, esc, tab, backspace, delete, win, ctrl+c, ctrl+v, ctrl+a, alt+tab, alt+f4, win+d, f5, up, down, left, right, pageup, pagedown, home, end.',
    inputSchema: { type: 'object', properties: { device, key: { type: 'string' } }, required: ['key'] },
  },
  {
    name: 'open_app',
    title: 'Open an app',
    description: 'Android: open an installed app by its name (as shown under the icon) or package name; use list_apps to see them. Windows: run a program, file or web address (for example notepad, calc, explorer, chrome, https://example.com).',
    inputSchema: { type: 'object', properties: { device, name: { type: 'string' } }, required: ['name'] },
  },
  {
    name: 'list_apps',
    title: 'List apps',
    description: 'Android only: list the installed apps that have an icon (name and package).',
    inputSchema: { type: 'object', properties: { device } },
    annotations: { readOnlyHint: true },
  },
  {
    name: 'mouse_move',
    title: 'Move the mouse',
    description: 'Windows only: move the mouse pointer to x,y (screenshot coordinates) without clicking, for example to show a hover menu.',
    inputSchema: { type: 'object', properties: { device, x: num('X.'), y: num('Y.') }, required: ['x', 'y'] },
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

export const TOOL_NAMES = new Set(TOOLS.map((t) => t.name));
export const LOCAL_TOOLS = new Set(TOOLS.filter((t) => t.local).map((t) => t.name));
export const PUBLIC_TOOLS = TOOLS.map(({ local, ...t }) => t);
