# Clipboard and file transfer

The "Clipboard and file transfer" page of the open panel has two columns: the clipboard history on the left and the file transfer on the right. Their settings are under Settings › Clipboard and Settings › File transfer; the page's switch and size are under Settings › Expanded view.

Under Settings › Page layout › Show the page can show only the clipboard or only the file transfer, which then fills the page. While only the clipboard shows, files dragged onto the panel are not added to the file transfer, and the collapsed view does not show their number. The arrangements below apply only while both columns show.

Drag the divider between the columns to change their widths; double-click it to go back to 60% for the clipboard and 40% for the file transfer. Under Settings › Page layout the columns can also be stacked: the active column sits directly on the panel with the same margins as side by side, while the other collapses into a narrow sidebar showing its icon, vertical name and entry count, separated by a hairline divider. Click that sidebar, the active column's title, or the page's button once more to switch columns. Three more ways of switching can be turned on under Settings › Page layout: turning the wheel over the sidebar (either way switches), a middle click (on by default), and a two-finger sideways swipe on a touchpad (on by default, either way switches).

Each column can show its entries in several ways, chosen for each under Settings › Page layout and combined freely. By default the clipboard shows one line an entry and the file transfer two:

- Clipboard: one line; three lines (each entry three lines high, with up to three lines of its text at the left and, at the right, when it was copied, its characters or a picture's size, and the application it came from); blocks (in as many columns as the width holds, a picture filling its block).
- File transfer: one line; two lines (a large icon at the left, the size and the date changed under the name); grid (large icons over the names, in as many columns as the width holds); row (a single row, scrolled sideways with the wheel); column (a single column, suited to a narrow file transfer).

In the grid, the row, the column and on two lines, picture files show a thumbnail. With "Show file extensions" off under Settings › File transfer, names no longer end in an extension such as `.docx`; the search still looks through the whole name, and the details show it. With the pointer on a file, three buttons appear: show in folder, remove, and details.

## Clipboard

BrimDeck keeps the text and pictures you copy, newest first.

- **Display**: text shows its first line, with the number of further lines at the end; a link shows its domain and path in two colors, code in a monospaced font, a color value with a swatch, and a picture as a thumbnail with its size.
- **Click**: pastes the entry into the window you are working in. With "Click copies only" on under Settings › Clipboard, a click only copies the entry, which moves to the top, and you paste it yourself.
- **Hover**: buttons appear at the right of the entry: Add to favorites, Paste as plain text (not on pictures), Delete, and Details.
- **Right-click**: Paste, Paste as plain text, Copy only, Details, Edit (text), Add to category, Add to favorites, Delete.
- **Details**: the whole panel shows the entry in full, with the app it came from, the time, and its length or size; a link can be opened in the browser.
- **Drag out**: drag the entry into another app.

### Keeping formatting when pasting

If the original copy is still on the Windows clipboard, clicking the entry or choosing “Paste” or “Copy only” leaves it intact. The receiving app can use all the formats the source app provides.

After you copy something else, BrimDeck restores saved formats such as HTML, RTF, Excel BIFF and XML Spreadsheet. Each entry can store up to 16 MiB of additional formats. Formats that exceed the remaining space are skipped. Objects that depend on the source app may no longer work. The receiving app decides how to display the content.

Copying the same text again updates its formatting. Editing the text removes the formatting. “Paste as plain text” leaves the saved formats in history for later use.

### How long entries are kept

- The history is stored only on this PC, not encrypted.
- Ordinary entries are cleared when BrimDeck exits by default.
- With "Keep history after exit" on in Settings › Clipboard, ordinary entries stay after BrimDeck exits, and entries older than "Keep for" (1 day, 7 days or 30 days; 30 days by default) are deleted. The time counts from the last copy.
- What is in Favorites, or in a category set to "Kept", stays until you delete it, whatever the two settings above.
- The entries' text is held in memory, to show and search it; the formatting copied from web pages, Word and other apps, and pictures, are kept on disk and read only to paste or show them. With common content, 9,000 entries use about 30 MB of memory.
- One entry holds up to 1,000,000 characters; longer copies are not recorded.

### What is not recorded

- With "Record the clipboard" off under Settings › Clipboard, nothing is recorded.
- Copies from the apps under "Apps not recorded" are not recorded.
- Copies that an app marks as not to be kept in clipboard history, as password managers do, are not recorded.

### Favorites and phrases

Favorites is the fixed first category, and what is in it is always kept. Right-click any entry and choose "Add to favorites" to put it there.

A phrase is text you write directly, without copying it first: choose "New phrase" under Settings › Clipboard › Favorites, type it and save.

### Emoji and symbols

Favorites opens on Saved, which lists your saved clips and phrases. Choose Emoji or Symbols to show group icons on the right. If they do not all fit, roll the mouse wheel over the icons to browse them horizontally. Click an icon to jump to that group.

- **Click**: types the emoji or symbol straight into the window you are typing in; the panel stays open, so you can type several in a row. Typing does not go through the clipboard: what you copied stays there, and nothing is added to the history. With no window to type into, it is copied instead, and "Copied" shows at the right of the column's title. A window run as administrator works as pasting does: the first time, you approve the system's permission prompt.
- **Recently used**: the top row of each page holds what you used last, up to 30, kept apart for the two pages.
- **Groups**: the emoji page has Smileys & Emotion, People & Body, Animals & Nature, Food & Drink, Travel & Places, Activities, Objects, Symbols and flags, and Kaomoji; the symbols page has Punctuation, Numbering, Math, Superscripts and subscripts, Arrows, Units and currency, Shapes, Greek letters, Pinyin and Other. Click a group's icon above the list to go to it.
- **Search**: use the toolbar's search box to find them by their Chinese or English names and keywords, such as "heart" or "degree".
- **Right-click**: Copy; in the recent row, Remove from recently used as well.

The emoji page lists only the emoji this PC's emoji font draws as one picture; most flags and family groups show on Windows as letters or as several people, and are left out. The emoji's names and keywords come from Unicode CLDR.

## File transfer

The file transfer holds files you will need shortly. It keeps only where each file is, never a copy, and the original files are not touched.

- **Put in**: drag files or folders onto the notch, the capsule or the open panel. Dragged onto the collapsed panel, it opens on this page; move away without dropping and the panel goes back to how it was. You can also drop onto a category's name.
- **Click**: pastes the file into the current window. It becomes an attachment in a chat window, and a copy in the current folder in File Explorer. The paste happens once the system's double-click time has passed.
- **Double-click**: opens the file or folder with its default program, without pasting.
- **Select several**: hold Ctrl or Shift and click to select several files, then paste, share, drag out or remove them together.
- **Right-click**: Paste, Share, Open, Show in folder, Copy path, Details, Add to category, Remove from the file transfer, Delete the original.
- **Share**: choose "Share" in the right-click menu or in a file's details to open the Windows share sheet and send files to WeChat, mail, a nearby PC and so on. Which apps it lists depends on the installed apps that accept shares. Folders and shortcuts cannot be shared.
- **Drag out**: drag a file to where you need it; a button in the column's title row drags out all files at once. By default the left button copies and the right button moves; Settings › File transfer › Drag files out swaps them. While you drag, a word beside the pointer says whether letting go there copies or moves.
- A file whose original has been moved or deleted is marked "Missing".
- The notch and capsule can show how many files the file transfer holds.

## Categories and search

- The clipboard and the file transfer each have their own categories, made, renamed, reordered and deleted under Settings › Clipboard and Settings › File transfer. An entry or a file can be in several categories.
- Each category can have a rule for what goes in by itself. The clipboard's conditions cover the kind of content, the text (contains, starts with, ends with, a built-in format or a regular expression), a link's domain and the app it was copied from; the file transfer's cover the file type, extension, file name and folder. Several conditions can require any or all of them.
- The clipboard's kinds of content are text, emoji, symbol, formula, link, code, color and picture, and each entry is exactly one of them:
  - **Emoji**: the whole entry is emoji, 50 at most, such as "😀👍". Text with emoji in it is still text.
  - **Symbol**: the whole entry is symbols, 32 at most, such as "→", "★", "℃", "①" or "±". A "+" or "-" alone, or another mark on the keyboard, is not one. Emoji and symbols together are emoji.
  - **Formula**: LaTeX (such as `$x^2 + y^2 = r^2$` or `\frac{a}{b}`), MathML, and formulas written with mathematical characters (such as "a² + b² = c²" or "x ≥ 0"). One typed with keyboard characters alone (such as "y = 2x + 1") cannot be told from a setting or code, and is not taken as a formula.
  - **Text**: not emoji, symbols or formulas.
- A clipboard category can be set to "Kept"; otherwise what is in it is cleared with the rest of the history, and its label shows "Cleared on exit" or the length kept.
- The search button at the top right of the page searches the clipboard and the file transfer together.

## Where the data is stored

The clipboard history, the file transfer's list and the categories are stored in `%LOCALAPPDATA%\BrimDeck\shelf.dat`, and copied pictures and formatting in `%LOCALAPPDATA%\BrimDeck\shelf\`. Both are not encrypted, used only on this PC and never uploaded. See [Data and privacy](privacy.md).

When BrimDeck cannot read `shelf.dat`, the top of the clipboard page, Settings › Clipboard and Settings › File transfer say so:

- **It cannot be read right now** (another program is using it, for example): BrimDeck leaves the file as it is and keeps trying. Once it is read, the earlier history and categories are back, joined by what was added meanwhile. If it cannot be read before BrimDeck exits, what was added meanwhile is not kept.
- **The data folder is unavailable** (its drive is not connected, for example): new copies are not recorded until it is back.
- **The file is damaged**: it is set aside in the `shelf\` folder as `shelf.unreadable-date-time.dat`, and new content is saved as usual. The pictures of the earlier history are kept with it; once you delete that file, they are cleared at the next start.

### Left and right file drags

- Copy: the original stays where it is, a copy goes to the new place, and the file stays in the file transfer.
- Move: the original goes to the new place and leaves the file transfer.
- Chat apps and browsers cannot take a move; files dragged there are always copied, and the word beside the pointer then says "Copy".

Settings › File transfer › Drag files out has two choices: "Left copies, right moves" (the default) and "Left moves, right copies". A right drag does its action directly, without the shell's drop menu. A right click without dragging still opens the entry menu.

The optional remove-after-copy/link setting defaults off. When enabled, a moving drag successfully accepted as Copy or Link by an external application removes its transfer entries without deleting the original files. Canceled or rejected drops, Explorer, internal drops and Ctrl-copy gestures retain entries. Success means the target reported accepting the drop, not that an attachment finished uploading. Other file managers reporting Copy are also subject to this option.

### Copy notices

Settings › Clipboard › Notify on the island when copying is on by default. After text or an image is copied, the unified [notices](notices.md) system briefly shows "Copied" with a text summary or image dimensions on the collapsed island as a level-1 (plain) notice; it is not kept in notice history.

- Text longer than the island scrolls automatically; rapid copies update the active notice in place so only the latest shows. The indicator brightens once.
- Clicking the notice opens the clipboard page. Hovering opens the panel according to your usual page settings.
- Copy notices require clipboard recording, the clipboard page, and island notices enabled, respecting excluded apps, clipboard privacy markers, and BrimDeck's own clipboard writes. File copies are excluded.
