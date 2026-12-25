# Notices

When a notification arrives, the notch, capsule or indicator grows out of its place and shows the application's icon, title and summary; hover for about a quarter of a second or click to see the details, and a few seconds later it returns to its shape. Opening the panel from a notice on the island opens the notices page with that notice; with Settings › Notices › General › Open the notices page from a notice off, it opens on the page chosen under Settings › Expanded view › Page shown on opening (the last viewed page when "Part under pointer" is chosen), while the notice's "Answer" button and the "Open notices" shortcut still open the notices page, and weather warnings and rain alerts still open the weather page. With Settings › Notices › General › No hover expand during a notice on, hovering does not open the panel while a notice shows, so the "Open" button and the others on the notch or capsule can be clicked; hovering opens the panel again once the notice is gone. By default Windows' own banners and notification center stay as they are and BrimDeck shows its own copy alongside; to see each notification only once, switch off an app's "System banner" on the "Apps" page (see below). Everything is processed on this PC, without any cloud service; with a [mailbox](mail.md) connected, only the mailbox's own server is contacted.

## Turning them on

Notices are turned on by either of two switches: Settings › Expanded view › Show notices (on by default), and "Notices" for the collapsed style in use under Settings › Collapsed view › Content (off by default; for the indicator, that of the capsule or notch it opens into). With either on, notices are received and arriving ones show on the notch, the capsule or the indicator; only with both off are they no longer received. The open panel shows the notices page only while "Show notices" is on.

To be left alone for a while, use "Pause notices" or "Quiet during focus and presentations" under Settings › Notices › General › Quiet times: meanwhile nothing shows on the island, and the notices still go to the notices page.

Both switches belong to a profile. When screens use different profiles (Settings › Displays and profiles), each screen shows notices by its own profile's switches; once every profile has both off, notices are no longer received.

The notch and the capsule can also show the "Notices" part, with the unread notices and the agents' sessions (see [Agents](agents.md)), off by default: under Settings › Collapsed view › Content you can turn "Notices" on or off, or drag it among the other parts. A notice counts as read once the notices page has shown it at the left (with "Show notices" off there is no notices page, and unread notices stay unread), and an agent session's notices count as one, read once the session has been shown at the left; with neither unread notices nor sessions the part shows nothing, and clicking it opens the notices page (without one, the panel opens as usual). Unread notices show as the icons of the apps they came from, stacked together (the newest at the right, at most 5, a missed call first), followed by the unread total. Under Settings › Notices › How notices show › Notices: switch off "Show app icons" to show a bell instead; switch on "Show the newest notice" (off by default) to show the sender and words of the newest unread notice after the icons, on one line ending in an ellipsis when too long, with the total after them when more than one notice is unread; switch off "Show agents" to show only the unread notices; switch on "Stack as one group" to stack the sessions' and the apps' icons in one group, the most urgent in front, with one word or number (by default they are two groups, the agents first). Without auto width, the part never widens the island: short of room, it narrows together with the quota rings, the system readings, the device batteries and the planner, each in proportion to its width, and scrolls back and forth in the room it keeps, stops at its start after three passes, and scrolls again when its content changes; with animations off it does not scroll, and what does not fit is cut where the right end fades. A notch on the left or right edge does not show the newest notice's words; short of room there, the tools drop their words, then each group keeps one icon. While a notice is unread, the indicator bar shows a dot in the theme's accent at its end, which goes once the notices page has shown the notice; it does not show while a notice's arrival plays.

Settings › Notices has two pages: "How notices show" sets how levels 2 and 3 look, and "Apps" sets which apps' notices are received and whether they show on the island. Then:

- The open panel gains a "Notice history" page (bell icon, with a red dot while there are notices you have not seen; a notice that popped up but that you did not hover or open, and did not see at the left of the page, still counts as unseen; unread notices in the list have a dot). It lists the notices kept, newest first: 30 rows at first, more as you scroll to the end. Each can be read, opened in its application, copied or deleted; notices can be paused or cleared. With the pointer on a row of the list, a delete button shows at the right end of its title line; a click deletes the row, as the delete in the row's right-click menu does.
  - The list is at the right by default, with the chosen notice at the left. Under Settings › Notices › General, set "List position" in "Expanded view" to "Left" and the two change places; the list keeps its width and stays folded or unfolded. What follows describes the page with the list at the right.
  - Notices of a chat application (WeChat, QQ, DingTalk, Feishu, Teams, Slack, Telegram and the like) with the same title are one conversation (a chat application's title is the chat's name): it takes one row in the list, showing its newest notice and how many it holds; the left side shows the newest, with the other messages in full under it (up to 20). The delete button deletes the whole conversation. Deleting a Windows app's notice also removes it from Windows' notification center; when that fails, the page briefly says "Still in Windows notifications", and the next sync may list the notice again if it is still there. Mail and every other application's notices take one row each.
  - A click on the icon or the title at the left, or on "Open app", opens the source application and, where possible, the conversation the notice belongs to: BrimDeck reads a notice's launch parameters (read-only) when the notice arrives and hands them to the application when you click, as a click on the notification in Windows' notification center would. They are saved with the notice in the encrypted notice history and never written to a log; so notices the application has already withdrawn from the notification center (such as QQ's earlier ones), and notices received before BrimDeck restarted, still open their conversations. When BrimDeck runs as administrator, the launch parameters are still opened with ordinary rights. Where there are none or the application does not support them, the application alone is opened.
  - The copy button copies the text (for a conversation with several messages, all of them in order of time); a right click on the text offers to copy the text or the title. A hidden verification code is not copied; use "Copy code" for it.
  - "All / Apps / Agents / Mail" at the right of the header filters the list by source: Agents are the notices of [agent](agents.md) hooks (the Windows notifications of these tools' own desktop apps are Apps), Mail is the new mail of your mailboxes and notices recognized as mail, and everything else is Apps. "Agents" shows only while agent hooks are installed or an agent notice is kept, "Mail" only while a mailbox is added or a mail notice is kept. "Unread" above the list shows only unread notices, together with the source filter. It is on each time BrimDeck starts; click it to list every notice. The double check at its right marks every notice in the list as read; it is dimmed while none is unread. The "⋯" menu at the far right holds "Pause reminders for 1 hour" ("Resume reminders" while paused), "Sync Windows notifications" (makes the list match the Windows notification center) and clearing: it deletes BrimDeck's own records only, whatever state the notices and agent sessions are in: a request waiting for an approval or an answer goes back to the tool that sent it, timers and reminders still to come are cancelled (events of the Planner page still remind), and an agent session at work goes on and is listed again when it next reports. For a moment afterwards the count says how many were cleared. Marking as read and clearing act only on the notices within the chosen source and search. On a narrow panel the filter shows icons.
  - Agent notices are listed by session: each session takes one row, named by the session's name in its tool (read for Claude Code and Codex), or else by its first prompt; the row shows its state in color: yellow while it waits for an approval or an answer, blue while it works, green once done, grey while idle. When a session starts, finishes, asks for an approval or asks a question, its row is updated instead of another notice being listed ("Done", "Wants to run a command"; the island still shows them). Under "Agents" the head says how many sessions there are and how many are in each state, the most urgent first; under "All" each session stands among the other notices by when it last changed. While the panel is open the rows keep their places; they are sorted again the next time it opens. The left side shows the selected session: an approval or a question is answered there, a working session shows its prompt, a finished or stopped one its prompt and its last reply (for a turn that began before BrimDeck started, Claude Code's prompt is read from its transcript). The clock button at the bottom left lists the session's turns on the right, each with its prompt, when it started, how it ended and how long it took, under the total time (each turn from its start to its end, without the time between turns) and how long ago the first turn began (only the total when the panel is narrow); click a turn to see its prompt and reply on the left. Sessions, with each turn's prompt and reply, are kept with the notice history for as long as it is kept, and are listed again after BrimDeck restarts (with the notice history’s “Keep for” set to “Until exit”, only until BrimDeck exits); a session done for 10 minutes turns idle, and a working session silent for 30 minutes turns idle, its turn ending unknown; a session that ended (its terminal closed, for example) stays as idle too. A session idle for 24 hours is marked “History”: still one row, listed last under “Agents” and left out of the counts. Clearing the notice history in Settings › Notices clears the sessions too, except those working or waiting for you. There is no limit on how many sessions are listed. The delete button takes a session off the list; it comes back when it next reports.
  - Sessions also show how fast the model writes (tok/s, output tokens per second): at the bottom right of each session's row, the speed of its current turn, so far while the turn runs; on the left, the session's details list the turn's figures under the title, and which ones is up to you (see [Checking usage](agents.md#checking-usage-and-returning-to-a-window)); in the turns list, each turn shows its speed at the bottom right too. The speed is read from the session records the tool keeps on this PC: each model response's output tokens over its generation time (only the time it was writing when every response of the turn has complete timing, otherwise from sending the request); a turn's speed is the output of its responses over their time together, so the time spent running tools or waiting for an approval or an answer is not counted. Thinking tokens count as output. Hover over a speed to see the turn's input, cache write, cache read and output tokens, the generation time and the number of responses. No speed shows before the first response of a turn ends or for a turn with no complete response. Supported tools: Claude Code, Codex, CodeAgent, Antigravity, Grok Build (agents running on this PC), Kimi Code, DeepSeek Harness, OpenCode 2.x, ZCode, TRAE, TRAE CN, CodeBuddy (CLI and CN IDE), WorkBuddy, WorkBuddy AI, Command Code, QwenWork CN, Qoder and Qoder CN. TRAE records times to the second only, so a very short turn may be off. The Qoder and Qoder CN CLI and desktop app record no token counts by default, so they show a speed only with the "CLI and desktop tokens" switch on: turning on Qoder or Qoder CN in Settings › Notices › Agents switches it on too, and it can also be switched on or off in the Qoder column of Settings › Quotas and usage (see [Supported tools](ai-tools.md)). A Qoder CLI or desktop app already running when the switch is turned on has to be opened again, the CLI from a newly opened terminal (a terminal already open keeps the environment variables it was opened with); conversations from then on show a speed. MiMo Code, Xiaomi MiMo, Doubao, Dola and the international CodeBuddy IDE record no time for each response, so they show no speed. Claude Code and Codex running in WSL show a speed too: their records are read by BrimDeck's agent in that distribution, so the distribution has to be turned on as the [WSL](#wsl) section below describes. Other tools can report a speed with `brim agent report`; see [Reporting the output speed](agents.md#reporting-the-output-speed).
  - The magnifier in the header searches the notices: in titles, text, app names and context lines, ignoring case; every word separated by spaces must appear. It looks through all kept notices, within the chosen source and "Unread". What matched is highlighted. Enter shows the first result at the left; Esc, or × on an empty box, closes the search. A hidden verification code is never found.
- Notices take the [panel theme](themes.md): they share the surface, gradient, scan lines, rim, shadow or glow and text colors of the notch, capsule, indicator and open panel. A glowing theme flashes once as a notice arrives. An application's color only marks a small dot, the progress ring and its initial, adjusted to read clearly on the theme.

## Arrival motion

Once a notice has grown to size, its surface moves like a viscous liquid for a moment and settles back to its shape:

- **Capsule**: both ends throw droplets and take them back as they refill; the glow along the top and bottom edges lights twice. The necks and droplets still joined to the body share its one continuous boundary (the rim, the gradient and the glass edge all follow it, with no line inside); a droplet that has parted has a boundary of its own.
- **Notch**: the two lower corners swell and the bulges run round the outline (always within 5 DIPs of it); the bulges are part of the body's outline, and the glow lights twice along that outline, thinning towards the shoulders.
- **Indicator bar**: no extra layer. The line first draws back a little (at most 5 DIPs), like a spring being loaded, and then grows into the card on the panel's opening spring; on the way back, once the card has returned to the line's place, it carries on a little past the line's length (at most 7 DIPs) and settles back. The size of the draw-back and the carry follows the weight of the notice.

The glow shows on light and dark desktops alike: behind the island a white backlight lies over a soft shade, and a line of light along the island's own edge flashes with it. On a long capsule or notch, long, low swells carry the liquid's motion from its ends to its middle.

How much of the motion plays follows the notice's level; see "Notice levels" below. The glow's and the droplets' colors and edges follow the [panel theme](themes.md); the pixel theme uses blocks. With BrimDeck's animations off or in high contrast it does not play, and the notice is as it was; the capsule's and the notch's motion takes the display's frames only while it plays, about two seconds, and the indicator's is the panel's own animation; nothing otherwise. Quota alerts and track-change prompts are drawn by the island itself and do not play it.

Notices follow the "Scale" setting (100% / 150%): their size, corners, droplets, glow and the indicator's draw-back and carry grow with it, as the collapsed form and the open panel do.

The capsule's and the notch's liquid motion is the design "胶囊通知动效" provided for BrimDeck by the maintainer MoFeng2223 (<https://claude.ai/artifact/JU9bvJp5PPNY85vpGgUX6C>); the indicator bar's motion (the draw-back and the carry) and the adaptation to every kind of notice and every theme are BrimDeck's own implementation.

## Notice levels

Each notice shows on the island at one level. The levels are fixed; they cannot be chosen for an app in the settings:

| Level | What shows |
|---|---|
| Subtle | Brief notices from BrimDeck itself (track changes, clipboard, quota and device batteries), agents' "Text only" notices, plug-ins and `-l plain`. Its motion (None / Rebound) and display time can be set under Settings › Notices › General; with Rebound on, the notch or capsule springs straight to the width of the notice's words, going slightly past it and back, while its words fade in and stay in the middle; when the notice ends, the island's own content appears once its width has settled. Indicator bars and single-slot notices keep their original look. |
| Flash | Used by apps' notices. Settings › Notices › General lets you choose Motion (None / Liquid / Rebound) and toggle Glow independently (Rebound combines cleanly with Glow), alongside display time and sound. On the indicator the glow is its breathing bloom. |
| Stay | Used by calls, ringing alarms, event reminders and approvals waiting for you. Supports None, Liquid or Rebound motion with Glow and sound until handled or the longest stay ends, playing again about every 3 seconds. With Rebound, the island springs to the notice's width once and stays there, then its ends spring out and back about every 3 seconds while the words in the middle stay still; with Glow on, the glow flashes between them. Rebound works without Glow. The glow can be set to another color. |

With an app's "Island" switch off on the "Apps" page, its notices only go to the notice history and do not show on the island.

How Subtle, Flash and Stay notices look is set under Settings › Notices › General: Subtle's motion (None or Rebound) and display time, Flash's motion (None, Liquid or Rebound), Glow switch, glow color, display time (0.5 seconds or 1 to 10 seconds, 3 by default) and sound, and Stay's motion (None, Liquid or Rebound), Glow, longest stay (10 seconds to 3 minutes, 1 minute by default) and sound. "Send a sample" beside each section sends a sample notice. The app's icon always shows left of the words, or the sender's picture when a message has one. Notices take the whole island; only a message that names a place with `--slot` replaces just one part.

When an app needs a different look, click the arrow beside its name under Settings › Notices › Apps and switch "Notice style" from "General style" to "Custom". That app's notices then follow its own settings, which come before the General page and the look a message asks for. Switching back to "General style" keeps the custom settings, and choosing "Custom" again brings them back. The custom style lists each kind of notice with its motion, Glow toggle, glow color and sound, and a display time for the kinds shown once; the play button at the right of each kind sends a sample notice. The kinds listed:

- Most apps have "Notices"; chat apps have "Messages".
- WeChat, DingTalk and Feishu add "Calls" while they read message content with "Show calls" on; a call stays on the island until answered, declined or the panel is opened.
- Clock, calendar and reminder apps add their alarms or event reminders, which always stay.
- Sources of the command line and programs have "Flash" and "Stay", the levels their messages ask for.

While WeChat, DingTalk or Feishu reads message content, its row also has "Show calls", on by default. Off, a call shows neither on the island nor on the notices page; BrimDeck still recognizes the call window, so that the taskbar flash during a call is not taken for a new message.

"Notice style" is "General style" by default and seldom needs changing.

### Sounds

Levels 2 and 3 can each have a sound; level 1 has none:

- Level 2's sound plays once as the notice shows. A notice plays it once, two sounds are at least a second apart, and a notice that no longer flashes because more than 3 arrived within 10 seconds plays none.
- Level 3's sound loops, its end joining its start without a pause, until the notice ends (the panel is opened, it is handled or closed, or its longest stay is over). No other sound plays over a loop.
- A notice that arrives while the panel is open only shows on the notices page; its sound plays once, a level 3 sound a single round. With several screens, a notice that arrives while the panel is open on any of them does not show on the others either.

The built-in sounds are made by BrimDeck as they play: Drop, Ding, Two notes, Arpeggio, Knock, Chord, Pluck, Soft, Glass, Digital, Bloom, Finished, Request and Query for level 2, and Marimba, Chimes, Morning, Phone, Beeps, Sonar, Ask, Knocking, Digital bell, Harp and Waiting for level 3. Pluck to Query and Sonar to Waiting are quieter, made for an agent's moments such as a finished turn, an approval or a question; Finished, Request and Query are what the agents' "Default" style plays for a finished turn, an approval and a question. Choosing one in the list plays it once.

You can use your own audio files: choose "Import a file…" in the list. WAV, MP3, M4A, AAC, FLAC and WMA are supported, up to 50 MB each. The file is copied into `sounds` in the data folder, to `flash` or `stay` by group, and can be chosen only in the group it was imported into; "Open folder" in the Sounds section opens `sounds`, and deleting a file there removes it. At level 2 a file plays for at most 10 seconds; at level 3 the whole file loops. A WAV file loops without a seam, while MP3 and other compressed formats may leave a very short gap. When the chosen file is missing, the level's default sound plays.

Notices of level 2 and level 3 play their sound wherever they come from, those of Windows apps included. Most of those apps bring a sound of their own, which Windows still plays with their banner off, so you may hear two; to avoid that, turn the app's notification sound off in Windows' notification settings, or choose "None" as the sound. An app with a custom notice style plays the sound chosen there. No sound plays during focus, presentations, the lock screen or a pause. The volume is set in the Sounds section; 0 mutes them all.

The level is the first of these that applies:

1. You turned the app's "Island" switch off: notices page only.
2. A call, a ringing alarm, an ended countdown, an event's reminder and an approval waiting for you are level 3.
3. The level its sender asked for (BrimDeck's own features, plug-ins, and `-l` on the command line).
4. Any other notice is level 2.

A notice that stays ends when:

- you click it, rest the pointer on it so the notices page opens, or open the panel (on any screen: it ends on every screen, even when they use different profiles);
- its source no longer has it: it was cleared from Windows' notification center (BrimDeck finds out the next time it reads the whole list), the alarm or countdown was stopped, the sender closed it with `brim-notify close` or sent the same `-r` key again at another level;
- it has shown for its longest stay: 1 minute by default, 10 seconds to 3 minutes under level 3 on the "How notices show" page; a sender that gives a shorter `--timeout` gets its own time. Once gone from the island, the notice stays on the notices page, where it can still be handled.

While it shows, other notices go to the notice history and wait as usual; a normal notice that waited over 30 seconds is not shown late. With BrimDeck's animations off or in high contrast, every level only shows the words.

## Sources

| Source | What it is | Default |
|---|---|---|
| Windows app notifications | The current user's notifications in Windows' notification center: source, icon, time and text. Every app's notifications are received by default; to stop receiving an app, switch off its "Receive" under Settings › Notices › Apps: the common apps are always listed at the top; any other app is added with "Add app", from the apps that have sent notices lately, the running apps or an executable. Removing one goes back to the default. An app added from "Sent notices lately" is the sender itself; an app added from the running apps or as an executable may have its notices sent by another program, and its settings then do not apply. Messages inside applications are not read. A notification is removed from the notification center only when you delete its notice on the notices page, or when "Let the command line list and remove all notices" is on and `brim notify remove` removes it. | On |
| WeChat new messages | WeChat for PC does not send Windows notifications. While "Receive" is on in WeChat's row on the "Apps" page, its flashing taskbar icon shows "WeChat has new messages"; the messages and their senders are not read. Reading message content is a choice of its own, below. | On |
| brim-notify | `BrimDeck.Notify.exe` on Windows and `brim-notify` in WSL send notices directly. | On |
| WSL desktop notifications | Standard desktop notifications (freedesktop D-Bus, such as `notify-send`) in the chosen distributions. | Off, per distribution |
| Mailboxes | New mail in the mailboxes you connect: the sender, the subject and the start of the text. Added under Settings › Notices › Mailboxes; see [Mailboxes](mail.md). | None connected |

### Common chat apps

BrimDeck reads the notifications apps send to Windows, so a chat app's messages reach the island only while its desktop notifications are on. WeChat, WeCom, DingTalk and Feishu send no Windows notifications and are noticed in other ways. "Common apps" on the "Apps" page always lists WeChat, WeCom, QQ, DingTalk, Feishu and Telegram, each saying under its name whether it is being received; opening a row shows the settings to turn on.

| App | What to turn on |
|---|---|
| QQ | Sends Windows notifications by default. If nothing shows, check that message notifications are on in QQ's settings and that Windows allows QQ's notifications under Settings › System › Notifications. |
| Telegram | By default it only shows popups of its own and sends no Windows notifications, so BrimDeck receives nothing. In Telegram, open Settings › Notifications and Sounds, scroll down to "System integration" and turn on "Use Windows notifications"; then check that "Desktop notifications" at the top of the same page is on, with "Name" and "Text" ticked. Notices then show the chat's name and the message, with the sender in groups. Telegram's incoming calls are not shown. |
| DingTalk | Sends no Windows notifications. By default its flashing taskbar button tells of a new message; it can read message content instead, see [DingTalk](#dingtalk-two-ways-of-being-noticed) below. |
| Feishu | Sends no Windows notifications. By default its flashing taskbar button tells of a new message; it can read message content instead, see [Feishu](#feishu-two-ways-of-being-noticed) below. |
| WeChat | WeChat for PC sends no Windows notifications. By default its flashing taskbar button shows "WeChat has new messages"; it can read message content instead, see [WeChat](#wechat-reading-message-content) below. With several WeChats running, "Open app" opens the one that received the message, also when it was closed to the tray. |
| WeCom | WeCom for PC sends no Windows notifications and shows no message banner; its flashing taskbar button shows "New message". WeCom opens the text of its interface only to the screen readers it approves, and its message database on this PC is encrypted, so the sender and the content cannot be shown. Incoming calls are not shown as calls. |

QQ and Telegram also need their notifications allowed under Windows Settings › System › Notifications, with Do not disturb off. WeChat, WeCom, DingTalk and Feishu send no Windows notifications and do not need this. When an app's "System banner" is off on the "Apps" page, Windows no longer pops up its banners, but its notifications still go to the notification center and BrimDeck reads them as before.

### WeChat: reading message content

WeChat for PC sends no Windows notifications, so by default only its flashing taskbar button tells of a new message. With WeChat's row opened in Settings › Notices › Apps and "How it is noticed" changed from "Taskbar flash" to "Read message content" (choosing it asks for confirmation), BrimDeck reads the chat list in WeChat's window instead:

- A notice shows the chat's name and its latest message (with the sender in a group), and a chat's messages are kept together on the notices page; "Open app" opens WeChat on that chat.
- The notices page can reply: the text is sent through WeChat's own input box and Send button, and WeChat normally stays in the background, minimized if it was; when the chat cannot be opened there, WeChat is brought to the front and the reply tried once more. Nothing is sent while WeChat's input box holds unsent text.
- WeChat's window may be minimized, but do not close it to the tray (the close button at its top right). In the tray nothing can be read and only the taskbar flash shows "New message"; reading resumes once the window is open again.
- Keep the chat list scrolled to the top. WeChat gives out only the chats in view, and a chat with a new message moves to the top of the list; with the list scrolled down, a new message shows only as "New message". When the message is read later, its content takes the place of "New message" instead of showing a second time.
- With several WeChats running at once (each signed in to its own account), each WeChat's window is read. A chat is opened and answered in the WeChat its message came from, and chats of one name in different WeChats are kept apart.
- Only the latest message of each chat is read; of several messages in a row, those in between may be missed. A muted chat tells only of a message that mentions you, "Official Accounts" and "Service Accounts" tell nothing, and nothing is told while you are using WeChat. A chat read in WeChat has its notices marked as handled.

This changes the running WeChat. WeChat exposes its interface only when it detects a screen reader; BrimDeck changes the one byte in the WeChat process's memory that says accessibility is on from 0 to 1, then reads the chat list through Windows' UI Automation. It changes none of WeChat's files, injects no code and does not read WeChat's database. Going back to "Taskbar flash" or exiting BrimDeck writes 0 back. WeChat does not support this: it may make WeChat unstable or stop working after a WeChat update. Whether to turn it on is your decision.

### DingTalk: two ways of being noticed

DingTalk sends no Windows notifications: its message popups and call windows are its own. With DingTalk's row opened in Settings › Notices › Apps, choose "How it is noticed". DingTalk's settings are in the menu of your profile photo and name in its upper-left corner: choose "Settings", then "Notifications".

- **Taskbar flash** (the default): "New message" when DingTalk's taskbar button flashes; no message content is read. Select "Message taskbar icon blinks" under DingTalk's "Notifications".
- **Read message content**: when DingTalk shows a message popup or a call window in the corner of the screen, BrimDeck reads its text through Windows' UI Automation. A message shows the chat's name and its text (with the sender in a group), and a missed call shows as "钉钉电话" (DingTalk call). Voice and video calls and meeting invitations show as incoming calls until answered, declined or given up. Under "Notifications", select "Message Desktop Notifications" and choose "Show message details", then select "Message taskbar icon blinks"; for calls, on the same page under "Calls & Meetings Notifications", select "Display call/meeting invitation notifications".

DingTalk shows message popups only for one-on-one chats, @mentions, people you follow and red envelopes; a group's other messages only make its taskbar button flash, so with "Read message content" they still show as "New message". With "Hide message details" chosen in DingTalk, the popup only says that a message arrived, and no content can be read. With "Display call/meeting invitation notifications" cleared, DingTalk for PC no longer receives voice and video call invitations (DingTalk says so when it is cleared): a call shows no call window and no missed-call popup, DingTalk's taskbar button only flashes once, and BrimDeck can show only "New message". A muted chat, and meetings while "Do not disturb in desktop video conferencing" is on, may show no popup. BrimDeck does not change DingTalk, click its windows or read its files.

### Feishu: two ways of being noticed

Feishu sends no Windows notifications: the banner of a new message is a window of its own. With Feishu's row opened in Settings › Notices › Apps, choose "How it is noticed". Feishu's settings are under "Settings › Notifications" after clicking your profile photo in its upper-left corner.

- **Taskbar flash** (the default): "New message" when Feishu's taskbar button flashes; no message content is read. Select "Message notifications" under Feishu's "Notifications". While Feishu's window is in front, its button does not flash, so nothing is told.
- **Read message content**: when Feishu shows a message banner in the corner of the screen, BrimDeck hides that banner at once, reads the chat's name and the message in it through Windows' UI Automation, and shows them on the island instead. This works with Feishu's main window minimized, closed to the tray or showing another page. Under "Notifications", select "Message notifications" and "Banner notification", and choose "Show message details".

Feishu shows no banner and does not flash its taskbar button for a muted chat, so such messages do not show on the island; the chat you are looking at in Feishu has no banner either. With "Read message content" chosen, if "Banner notification" is off in Feishu, messages are still told as "New message" by the taskbar flash; if "Hide message details" is chosen, the banner only says that a message arrived, and no content can be read. Feishu's banner about a new version shows as usual. BrimDeck only hides Feishu's message banners: it does not change Feishu's files, click its windows or read its data, and a message whose banner was hidden stays unread in Feishu.

### Windows: event log mode and polling

After Windows grants notification access, BrimDeck first queries the current user's notification database in read-only mode. Background checks can read the full list through SQLite and parse only new or changed notices. When a new notice has an unsupported format, BrimDeck asks Windows for that ID alone. It retries later if the database is locked. If even the list of IDs is unavailable, BrimDeck keeps the current list and uses individual IDs from the delivery log. New notices may be delayed if the log is also unavailable.

On some PCs, the Windows notification APIs cause heavy disk writes by the notification service. BrimDeck calls the Windows API for the entire list only when you click “Sync Windows notifications” and the database cannot provide the list.

As an ordinary desktop program BrimDeck gets no change events from Windows. Windows' push notification platform writes an entry to its log (Applications and Services Logs › Microsoft › Windows › PushNotification-Platform › Operational) for every notification delivered to the current user, and any user may subscribe to that log, so BrimDeck uses **event log mode** by default: about 0.1 s after an entry (a batch of entries is taken together) BrimDeck reads the one notification it names by its id, checks that the id and the application match, and shows it at once. This does not wait for a reading of the whole list, not even the first one after starting or waking (after waking, an entry logged before that reading begins counts as arrived during sleep). An entry without a usable id or application, or a notification that cannot be read or belongs to another application, is left to a full reading instead. The whole list is read in the background: after starting, being granted access or waking (notices already there are not shown again; those that arrived during sleep are recorded as missed), every 60 seconds as a safety check, and to learn which notices were cleared. A clear entry does not say which notice went, so that reading comes at most every 30 seconds; a notification Windows cannot return yet (Windows writes the log entry a little before the notification can be read) is looked up again every 0.1 seconds, up to 5 times; if it is still missing, or after an entry or a lookup that could not be trusted, that reading comes within about a second (unless a clear is already waiting). A lookup Windows does not answer within 5 seconds (seen after waking) counts as a failure: BrimDeck takes the notification listener again and reads the whole list.

When that log is turned off (by group policy, say), cannot be subscribed to or keeps failing, BrimDeck **polls** instead: every 2.5 seconds it checks for a new notification and reads the whole list every 15 seconds. The status line in the settings shows which mode is in use.

Early test builds offered an identity package (`BrimDeck.Notices`) that needed Developer Mode, for an event mode; it is no longer needed, and the installer no longer manages it. If you registered it, remove it in PowerShell with `Get-AppxPackage BrimDeck.Notices | Remove-AppxPackage`, and turn Developer Mode off again if you do not need it otherwise.

If Windows has not yet decided whether BrimDeck may read notifications, the settings page shows "Allow access". A refusal can be changed in Windows Settings › Privacy & security › Notifications.

### Windows: an app's own notification banners

Settings › Notices › Apps › System banner (set per app). This switch is Windows Settings › System › Notifications › an app › "Show notification banners", shown as it is now. Switched off, that app's notifications no longer pop up in the corner of the screen and show once, on the island; they still go to the notification center, where BrimDeck reads them.

- **What changes**: only the DWORD value `ShowBanner` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\<app id>` of the current user: set to 0 when switched off, deleted when switched on (Windows reads no value as on). No administrator rights are needed and nothing is restarted.
- **It lasts**: as when changed in Windows Settings, it stays after BrimDeck exits or is uninstalled. After a change in Windows Settings, the switch follows when you come back to BrimDeck's settings window.
- **Which cannot be changed**: BrimDeck itself; apps whose notifications are off in Windows (the switch shows off and cannot be changed, with a note under the name). Sites in a browser share the browser's setting.
- **Sound**: only the banner goes, not the sound. Measured on Windows 11 26300: with `ShowBanner` at 0 no banner appears and the notification sound still plays; turn off "Play a sound" for an app in Windows Settings to silence it.
- **Note**: `ShowBanner` is not documented by Windows, and a later version may stop reading it. BrimDeck reads the value back after writing it and says so under the app's name when Windows did not keep it; if banners still appear with this off, turn them off per app in Windows Settings › System › Notifications.
- **Changes left by earlier versions**: earlier versions turned banners off only while BrimDeck ran and recorded the previous state in `%LOCALAPPDATA%\BrimDeck\notice-banners.json`. While that file is there, BrimDeck restores what it records when it starts and when it is uninstalled, and then deletes it.

### Windows: application names, icons and categories

The application id in a Windows notification does not always say which application sent it. BrimDeck handles these cases:

- **Web apps installed from Edge** (such as WhatsApp Web or Facebook): named after the site, for example "WhatsApp", not Microsoft Edge. Each site is a separate application with its own rules. A trailing line that repeats the site's address is dropped.
- **Site push notifications in Chrome and other browsers**: the browser adds the site's address as the last line. BrimDeck drops that line and tells sites apart, for example "Gmail · Google Chrome", so you can add one site alone or give it its own settings. Notifications with only two lines are left as they are.
- **Desktop programs without a Start menu shortcut**: the name and icon they registered are used (registry `Software\Classes\AppUserModelId` of the current user or of the computer, as for Windows Security; the icon only from a local file).
- **Notifications Windows gives no application for**: the application id the notification was filed under is looked up in Windows' notification database and, as in Windows' notification center, shown as the name (for example "YaluDevAgent"); such an app can be set apart as usual. A notification whose application still cannot be told shows as "Unknown app", with a letter for its icon; it cannot open its app or be set apart.
- **Common programs Windows gives no name for**: Bilibili, DingTalk, Gemini, classic Outlook and others take a name BrimDeck knows; Electron programs installed with Squirrel (Discord, Slack) are named after their program.
- **Tray balloons of older programs**: shown as "Tray app" when Windows gives no name, rather than a long number; desktop programs known only by their path are named after the program file.
- **Default categories**: Windows notifications carry no category. Notices from the Claude, Codex (ChatGPT) and Gemini desktop apps and Grok Build are marked "Task"; Windows system notices, Windows Security, NVIDIA App, Adobe Creative Cloud, Clash Party/Clash Verge, Snipping Tool, Lenovo and Intel utilities and similar are marked "Info"; chat, mail and browsers stay "Message".
- **Calls**: a notice from a chat application (QQ, WeChat, Teams, WhatsApp, Discord and others) or Phone Link that is a voice or video call ("Incoming call", "is calling you", "邀请你进行语音通话"…) gets the call mark and shows at once like an alarm (unless the application's "Island" switch is off); a missed call does not count.
- **Replaced notifications**: when an application updates its notification (QQ gathering new messages into one, for example), Windows removes the old one and adds a new one. If both come from the same application with the same title in the same reading, BrimDeck updates the existing notice instead of keeping two.
- **Emoji**: WPF draws no color fonts, so emoji are monochrome; sequences joined from several emoji (a family, the rainbow flag) may show as a box, and flags as two letters. This is a platform limit; the text itself is unaffected.

### WSL

When you switch a distribution on under "WSL (off by default)", BrimDeck:

- copies its notice agent to `~/.local/share/brimdeck/brimdeck-agent` of the distribution's default user, with `bridge.json` and a version stamp. The agent is built for x64 and ARM64, each with glibc (Ubuntu, Debian, Fedora and most others) and with musl (Alpine); BrimDeck picks the build by the distribution's `uname -m` and program loader. A distribution none of them runs on (32-bit ARM, RISC-V, or a C library at another place) is shown as not supported in the settings and is not tried again for 30 minutes;
- adds `~/.local/bin/brim-notify`. It is updated only while its content is exactly what BrimDeck wrote; any other file of that name, or a symbolic link, is left alone and shown as a conflict in the settings (then use `~/.local/share/brimdeck/brimdeck-agent notify`). Every file is written to a new temporary file and renamed into place, so nothing is written through a link;
- starts the agent through `wsl.exe` only while the distribution **already runs**. A distribution is never started for notices, WSL's configuration is not changed and the system's `notify-send` is not replaced. WSL 1 and WSL 2 distributions both work;
- the agent is itself a `wsl.exe` session, and while it runs WSL does not stop the distribution or its virtual machine. So the agent looks once a minute: once the user has had no process in the distribution for 5 minutes other than the agent, WSL's init and relay processes and the session plumbing (`systemd --user`, `(sd-pam)`, `dbus-daemon`/`dbus-broker`) — terminals and background jobs both count — it ends by itself, and WSL stops the distribution and frees its memory as usual. The settings show that the agent ended. It connects again when the distribution has stopped and runs again; if the distribution keeps running for another reason, BrimDeck starts the agent again at most once every 30 minutes, never in a loop.

The agent looks for the session bus in this order: `DBUS_SESSION_BUS_ADDRESS`, `$XDG_RUNTIME_DIR/bus`, `/run/user/<uid>/bus` (both only when owned by the user), and `~/.dbus/session-bus/<machine-id>-<display>` (a bus X11 autolaunched where there is no systemd). While there is none it looks again every 3 seconds.

The agent adapts to the session bus:

| Situation | What happens |
|---|---|
| No notification service | The agent becomes the session's standard notification service; the application's buttons appear in the details and are passed back to it |
| Another service, watching allowed | The agent watches without replacing it; that service's buttons are not offered |
| Another service, watching not allowed | Shown as a limitation; `brim-notify` still works |
| No session bus | Shown as a limitation; `brim-notify` still works |

As the notification service the agent says `body-markup`: markup in a body shows as plain text (tags removed, `&lt;` and the like decoded), while titles always show as sent. Notifications with an `x-canonical-private-synchronous`, `synchronous` or `x-dunst-stack-tag` hint (volume, brightness) update one notice per application and tag; those with the `transient` hint show as usual but are not kept with the saved notices. An icon that is a symbolic link within `/usr/share/icons` or `/usr/share/pixmaps`, leading only within them, shows as the file it leads to (Debian and Ubuntu install many theme icons that way); any other link is still not read.

To remove it: switch the distribution off in settings, then delete `~/.local/share/brimdeck` and `~/.local/bin/brim-notify` in the distribution.

## The brim command

`brim` is BrimDeck's command line; notices are its first group of commands. On Windows it is `brim.exe` in BrimDeck's folder, and in a WSL distribution you switched on it is `~/.local/bin/brim`. It starts for each call, hands the message to the running BrimDeck and exits; while BrimDeck is not running it exits with code 3 after about 2 seconds and does not start BrimDeck.

Setup adds BrimDeck's folder to PATH (the current user's when installing for the current user, the machine's when installing for all users), so a newly opened terminal finds `brim`; uninstalling takes that entry out and leaves the rest of PATH as it is. A terminal opened before installing has to be opened again. The portable copy does not change PATH. While BrimDeck's folder is not in PATH, terminals, scripts and the hooks of AI tools do not find `brim` and have to call it by its full path ("Copy command line path" gives the full path of `brim.exe`). Settings › Notices › Apps › Command line and programs then says "brim is not on PATH": "Add to PATH" adds it for the current user, and the same place says why when PATH could not be changed; the description beside the title has the steps to add it by hand (search the Start menu for "environment variables" › "Edit environment variables for your account" › Path under User variables › Edit › New), and "Copy folder" copies the folder to enter.

```text
# Show a notice
brim notify send "Build finished" "All tests passed"
# Name the source and the level (0 notices page only, 1 text, 2 flash, 3 stays)
brim notify send "Deployed" -s deploy-script -l 2
# The same -k key updates the same notice (a task's progress)
brim notify send "Deploying" -k deploy --progress 40
# Keep it until it is handled, then close it
brim notify send "Waiting for approval" -k deploy -l 3
brim notify close deploy
# Buttons, and wait for the choice: prints allow or deny
brim notify send "Run this command?" "dotnet test" -s "Claude Code" -k perm --action allow=Allow --action deny=Deny --timeout 5m
# Copy and open buttons are BrimDeck's to answer; nothing waits
brim notify send "GitHub code" "482913" --copy "Copy=482913" --open "Open page=https://github.com/login"
# A level 1 notice in the music part's place only, kept off the list
brim notify send "Switched to headphones" -l 1 --slot music --no-history
# Run a command, then show its result (exit code and time)
brim run -- dotnet test
# Check that BrimDeck receives notices
brim status
```

Options of `brim notify send`:

| Option | What it does |
|---|---|
| `-b/--body TEXT` | The body; it may also be the second argument |
| `-s/--source NAME` | The source's name; the environment variable `BRIM_SOURCE` names it for a whole script or hook. `brim` when not given. Settings › Notices › Apps lists sources by this name, each with its own choices |
| `--context TEXT` | A second line beside the source: a project, a branch, a session |
| `-l/--level LEVEL` | `silent`, `plain`, `flash`, `persistent`, or `0` to `3`. Not given, level 2; with the source's "Island" switch off, notices page only. How levels 2 and 3 look is decided under Settings › Notices › How notices show |
| `-c/--category KIND` | `message`, `task`, `success`, `warning`, `error`, `info`. A notice that stays glows orange, red or green for `warning`, `error` and `success` |
| `--glow "#RRGGBB"` | The backlight of a notice that stays; it comes before the category's color and the default color of the settings |
| `--slot PLACE` | Where a level 1 notice shows: `island` (the whole island), `usage`, `music`, `monitor`, `clock`, `transfer`, `devices`. Not given, the notice takes the whole island; when the collapsed island has no such part, or is the indicator, the notice takes the whole island |
| `--align SIDE` | `left`, `center`, `right`: where the icon and the words sit on the island |
| `-i/--icon PATH` | A local icon file; `none` shows no icon. A relative path is from the current folder |
| `--image PATH` | A picture in the icon's place (an avatar) |
| `-k/--key KEY` | The same key updates the same notice; `brim notify close KEY` closes it (from the same source) |
| `--id ID` | Shown once however often it is retried |
| `--progress N` | A task's progress, 0 to 100 |
| `--action KEY=LABEL` | A button: when it is chosen, `brim` prints the key and exits. Such a button makes `brim` wait; the first is the main button |
| `--copy LABEL=TEXT` | A button that copies the text |
| `--open LABEL=TARGET` | A button that opens a web address (http, https), a local file or folder, or `app:<application id>`. From WSL only web addresses |
| `--wait` | Wait until the notice is handled, closed or runs out of time |
| `--timeout DURATION` | How long to wait for the result, for example `5m`; 3 minutes by default, 30 at most. A notice that stays is on the island for at most the longest stay set under "How notices show", or this time when it is shorter |
| `--no-history` | Only show it on the island; do not list it among the recent notices |
| `--json FILE` | Read the whole message as JSON from a file, or from standard input with `-`; options given on the command line come over its values. The JSON should be UTF-8; on Windows, JSON that is not UTF-8 is read in the PC's code page (the console's for what is piped in, the system's for a file) |

Where a source's "Notice style" is "Custom" (Settings › Notices › Apps, the arrow beside its name), your settings come first: `--glow`, the category's color and `--icon none` then change nothing for it.

Buttons:

- At most 4. The island shows at most 2; the notices page shows them all. The island keeps its size, so one of the default width usually has room for the main button only; keep a label to a word or two, since a longer one is cut.
- BrimDeck decides whether the island shows buttons: it does when the panel opens on a click, on hover with a delay of 0.5 seconds or more, or with Settings › Notices › General › No hover expand during a notice on. Where resting the pointer opens the panel at once, it does not: the panel is open before a button could be reached, and the notices page has them. The indicator and a notice in one part's place show none. A coding agent's approval or question is the exception: its buttons always show on the island, see [Agents](agents.md).
- BrimDeck runs no command. When the target of `--open` is a file that would run (a program, a script, a shortcut), it is only selected in File Explorer. To have something done, wait with `--action` and let your own script do it.
- When BrimDeck recognizes a verification code or can open the source application, it adds "Copy code" and "Open" itself.

Waiting for an answer (`--wait`, or any `--action`):

- The command keeps its connection until you choose a button, close or delete the notice, it runs out of time, or its sender closes it with `close`.
- Such a notice always stays until handled and is always listed on the notices page, unless you turned its source's "Island" or "Receive" switch off.
- Ending the command first (Ctrl+C) closes the notice too.

Exit codes:

| Code | Meaning |
|---|---|
| 0 | Delivered (or kept quiet by your rules); when waiting, a button was chosen and its key is on standard output |
| 1 | Usage error (a message over 64 KB even with its texts cut to BrimDeck's limits included) |
| 2 | Refused by BrimDeck (a `close`, `stop` or `remove` that found no such key or id included) |
| 3 | BrimDeck is not running, notices are off, or no answer came in time (the notice may still show) |
| 4 | When waiting: the notice was closed or deleted without a choice, or its source's "Receive" switch is off |
| 5 | When waiting: it ran out of time |

`brim run` exits with the program's own code. Titles and bodies are cut to BrimDeck's limits before they are sent. A hook should fall back to its usual flow on exit code 3 rather than wait.

The JSON fields of a message match the options, for example:

```json
{
  "title": "Run this command?", "body": "dotnet test",
  "appName": "Claude Code", "context": "BrimDeck · mofeng",
  "level": "persistent", "category": "warning", "replaceId": "perm",
  "actions": [
    { "key": "allow", "label": "Allow", "style": "primary" },
    { "key": "deny", "label": "Deny" },
    { "key": "copy", "label": "Copy command", "type": "copy", "value": "dotnet test" }
  ],
  "timeoutMs": 300000
}
```

### Listing and removing notices

`brim notify list` lists the notices on the notices page, each with an id; `brim notify close` and `brim notify remove` find a notice by that id (`--notice`) or by the key it was sent with (`-k`).

```text
# List the notices (-s for one source only, --json for JSON)
brim notify list
brim notify list --json -s deploy-script
# Close: the notice ends on the island and stays on the notices page
brim notify close --notice 5112c23c8fcd4de886842687835782fa
# Remove: take it off the notices page, as deleting it there does
brim notify remove deploy -s deploy-script
brim notify remove --notice 5112c23c8fcd4de886842687835782fa
```

- Which notices: by default only those sent by `brim` and other programs. With "Let the command line list and remove all notices" on under Settings › Notices › Apps › Command line and programs (off by default), every notice is listed and can be removed, Windows apps' and WSL desktop notifications included. Any program on this PC can run `brim`, so turn it on only if they may read these notices.
- Removing a Windows app's notice also removes it from Windows' notification center. When that notification has changed in Windows or cannot be removed, only BrimDeck's record goes; `brim` says so and still exits with 0. A WSL desktop notification is removed from BrimDeck only.
- By key, the source must be the one the notice was sent with; by id, the source does not matter. `close` by id closes only notices of the command line and programs.
- Removing a notice whose sender waits for an answer (`--wait` or `--action`) ends that command as closed without a choice, with exit code 4.
- With "Hide verification codes" on, codes in the listed titles and bodies are hidden with dots too.
- `list --json` prints `{"scope": ..., "notices": [...]}`: `scope` is `cli` (only the notices of the command line and programs) or `all`; each notice has `id`, `origin` (`windows`, `taskbar`, `wsl`, `cli`, `brimdeck`), `source`, `key`, `title`, `body`, `context`, `category`, `kind`, `receivedAt`, and `unread`, `shown` (on the island now), `waiting` (its sender waits for an answer) and `closed` (its source closed or cleared it).

### The earlier name, brim-notify

`BrimDeck.Notify.exe` and `brim-notify` in WSL are still there and read their commands as before (`brim-notify "Title"`, `brim-notify close KEY`, `brim-notify timer 25m` and so on), with the same options as `brim`. New scripts should use `brim`.

## Time notices

Alarms, timers, countdowns, mail and event reminders are recognized and shown by kind:

| Kind | From | Shown |
|---|---|---|
| Alarm | Windows Clock's notifications for alarms, finished timers and finished focus sessions | High priority; "Open app" returns to Clock |
| Timer running (stopwatch) | `brim-notify stopwatch` | "Running 12:03", live; can be stopped |
| Countdown | `brim-notify timer` | "24:59 left" with a ring, live; shows again when it ends (high priority); can be cancelled or reminded again in 5 minutes |
| Alarm | Microsoft To Do reminders | As above |
| Mail | New-mail notifications of Outlook (new and classic), Mail and Calendar, Thunderbird, Foxmail and others; notifications of web mail in a browser (Gmail, Outlook on the web, QQ Mail, NetEase Mail and others); WSL desktop notifications with the `email` category; the mailboxes you connect (see [Mailboxes](mail.md)) | Ordinary notice |
| Event | Reminders of Microsoft 365 Calendar and Mail and Calendar; Outlook notifications that read as reminders ("In 15 minutes", "Now", or a line starting with "3:00 PM - 3:30 PM"); Teams meeting reminders and "meeting started"; Google Calendar reminders in a browser and web mail notifications that read as reminders; `brim-notify event` | High priority, "Starts in 14 min", "In progress"; for `brim-notify event` BrimDeck itself reminds before the start |

- Notices are sorted by the application's id (AUMID) and the notice's text, in memory on this PC; the original notification is not kept, and no mailbox or calendar is read (apart from the mailboxes you connect on the Mailboxes page; see [Mailboxes](mail.md)). The sorting is heuristic: Outlook's and Teams' reminder wording varies by version and language, and what is not recognized shows as an ordinary notice.
- The reminders of Clock, Outlook, To Do, Teams, Calendar and similar apps show by default; to stop one, add the app under Settings › Notices › Apps and switch off its "Receive".
- Alarms, ended countdowns and event reminders are high priority, show at level 3 and are not affected by the "at most 3 in 10 seconds" limit, but at most 3 ring per minute from one source (each Windows application on its own; brim-notify, and WSL applications, each share one); the rest wait their turn, so a script that sets many timers at once does not hold back another application's alarm. An application whose "Island" switch is off stays quiet as usual. While locked, presenting or paused they only count toward the summary. An event entered more than 10 minutes after its start is recorded as an ordinary notice. Windows notifications that arrived while the PC slept are recorded, not shown, on waking, except reminders raised in the last 10 minutes or for an event starting within 10 minutes either way, which still alert. At most 200 timers, events still to remind and running stopwatches are kept; beyond that, the one BrimDeck received first is dropped from the source holding the most (and the log says so), so other applications' reminders are not affected.
- The live words follow one shared second tick, which runs only while a running timer shows on the island or on the notice history page. Countdowns and events are worked out from the clock, again at once after waking or a change of the system time. A reminder missed by more than 10 minutes (asleep, BrimDeck not running) does not pop up; the list says "Ended at 15:30".
- Limits: Windows does not share the Clock app's running timers, stopwatch or alarm list, nor the snooze and dismiss buttons of its notifications, so a Clock alarm shows only when it rings and cannot be snoozed from BrimDeck; for a timer on the island use `brim-notify timer`. Calendar sync (reading Outlook's or Windows' calendar directly) is not supported yet; the applications' own reminder notifications are used.

```text
# count down 25 minutes, then remind (also 1h30m, 90s)
brim-notify timer 25m "Focus"
# count down to 15:30
brim-notify timer --at 15:30 "Meeting"
# a stopwatch showing the time elapsed
brim-notify stopwatch "Build" -r build
# stop the stopwatch, or cancel a countdown or event (same -s source as sent)
brim-notify stop build
# an event: reminds 10 minutes before and at its start
brim-notify event "Weekly" --at 15:00 --remind 10m --ends 16:00
# mark a plain notice as mail (or alarm)
brim-notify "New mail" --kind mail
```

- Times: `15:30` (the next 15:30) or a date and time such as `YYYY-MM-DD 15:30`, read in the time zone BrimDeck shows (Settings › General › Time zone, Windows' own by default; also from a WSL distribution set to another zone); or ISO 8601 with an offset, such as `YYYY-MM-DDT15:30:00+08:00`. A local time skipped by a daylight saving change moves to just after the change; a local time it repeats means the earlier of the two.
- Durations: `90s`, `25m`, `1h30m`, `2d`; countdowns from 1 second to 31 days, reminders at most 7 days ahead of the start, times from 1 day ago to 1 year ahead. A duration counts from when BrimDeck receives it, whatever the WSL clock says.
- Without `-r` a key is made up and printed on standard output, for `brim-notify stop KEY`; sending again with the same `-r` starts it over.
- Countdowns and events still running continue after a restart while the notice history is not set to "Until exit"; an event not reminded yet is not removed by the retention.

## How notices show

- A notice never takes the keyboard focus, and never pops up over the open panel or details you are using; while the panel is open, the bell only gets its red dot.
- Level 1 stays 3 seconds; level 2 stays 3 seconds by default, changeable on the "How notices show" page; hovering, opening the details or working it from the keyboard pauses the time.
- Subtle and Flash notices merge with others of the same rank in the same conversation. The island shows the latest text and a count for up to twice the usual duration. A conversation is identified by the app and title, or just the app if there is no title.
- Flash (level 2) immediately replaces Subtle (level 1), even during a rebound. Subtle notices wait for Flash to finish. Normal notices wait for high priority notices to finish. A persistent notice or one under the pointer stays in place.
- Notices of equal rank wait in arrival order until the current notice has shown for 1.5 seconds and its motion has finished. Alarms and calls skip this wait. Replaced notices do not replay. Any saved history remains available. Normal notices that wait over 30 seconds do not appear on the island.
- The island flashes at most 3 times in 10 seconds. Subtle notices do not count toward this limit, even with Rebound. Further Flash notices keep their priority and appear without light or ripples. Rebound still plays if selected.
- The icon and the words sit in the middle when they fit (the sender can place them at the left or right); longer words start at the left and scroll.
- Notices from brim-notify and WSL are judged by when their sender wrote them: a message that had already waited over 30 seconds (5 minutes for high priority) when it was sent only goes to the notice history, unviewed, and does not pop up. The sender measures the wait by its own clock, so a WSL clock that differs from Windows' does not mislead it; time-kind notices follow their own reminder times. The same message (same event id) delivered again after BrimDeck restarts is neither recorded twice nor shown while the notice history still hold it.
- A notice updated with `-r` takes the time of the latest message: it pops up as "Just now", not with the time of the notice it replaced.
- A notice that arrives under a resting pointer does not open its details by itself: move away and back, or click.
- A click on a notice on the island opens the notices page, with that notice at the top.
- Order: what you are working with > high priority notices > other notices > quota alerts > track changes. Alarms, ended countdowns and event reminders are high priority (see "Time notices").
- Under Settings › Notices › General › Collapsed view, turn on “Pop up notices on the indicator or when hidden” (off by default). Only Flash and Stay notices pop up by default. Click the arrow beside the info icon and turn on “Allow subtle notices to pop up” to include clipboard and quota alerts.
- Choose Off, Auto, Capsule or Notch separately for “On the indicator” and “When hidden”. Both default to Auto. Turning off the main switch keeps these settings.
- Notices appear at the indicator’s position. A panel hidden manually or by a window rule shows a popup only if enabled for that screen. The indicator returns or the panel hides again when the notice ends. Track changes neither change the indicator nor reveal a hidden panel.
- Nothing is shown while the session is locked or switched. During a Windows focus session, presentation mode and BrimDeck's own pause nothing pops up; afterwards one summary shows how many arrived. Windows' separate "Do not disturb" switch has no public interface and is not detected; use BrimDeck's pause instead.
- Several monitors: each screen shows notices when "Show notices" or the collapsed "Notices" is on in the profile it uses. If a screen's panel is hidden and popups while hidden are off, the notice stays in the notice history; it does not jump to another screen. The same notice shows once on each screen that shows notices and counts once toward the limit; handling it on one screen (a click, opening the notices page) ends it on the others too.
- Settings › Shortcuts › Open notices (unset by default): with a notice on screen it opens the details for the keyboard (Tab to move, Enter to choose, Esc to close); otherwise it opens the Notices page.

## Privacy

- Notice history is kept for 24 hours by default, at most 500, encrypted with Windows' per-user data protection (DPAPI) in `%LOCALAPPDATA%\BrimDeck\notices` (opened to the current user only; notices an earlier version kept in the install folder move there on first start). "Keep for" can be set to Until exit (memory only: then no application icons are kept on disk either), 1 hour, 1 day, 3 days, 7 days or 30 days, and the list can be cleared at any time. A reminder that rang or a stopwatch that stopped is kept for the retention from that moment.
- The folder the notices are saved in is neither read nor written when it is a link, belongs to another account, or lets other accounts change its files, and the settings say why; for the last, "Make it mine only" in the settings opens the folder to the current user and the system only. Before every read and write BrimDeck checks that neither the folder nor `notices.dat` is a link, and a `notices.dat` that is a link is never read. When the saved file cannot be reached for now (in use, its drive or network location not available), BrimDeck tries again later and writes nothing until then, so the full list is never overwritten; notices deleted or cleared meanwhile do not come back once the file is read. A file that is actually damaged offers to be cleared; one this account may not read (made by BrimDeck running as administrator, say) offers both trying again and clearing. Every save is on the disk itself before it replaces the old file, so a power cut does not leave a damaged file.
- Deleting a Windows app's notice on the notices page also removes it from Windows' notification center, and so does `brim notify remove` with "Let the command line list and remove all notices" on. Deleting a notice of another source, and clearing, remove BrimDeck's own records only and tell no source. Only closing a notice (its close button or Esc) reports a WSL desktop notification as dismissed by the user, as closing a desktop notification bubble does. Switching notices off or clearing also cancels what shows and everything waiting to show.
- Raw notification content, attachments and pictures are never saved. Icons come only from Windows or local files; nothing is downloaded. Network paths, links and shortcuts as icons are refused.
- The diagnostic log `notices.log` holds only error types, codes and code locations, never titles or bodies.
- The local channel accepts only the current user on this PC (a named pipe that refuses network access). A notice's content is only ever shown as text: it is never run and its links are never opened.
- Every Windows app shows notices by default; a common app, or an app added to the "Apps" page, can be kept off the island or stop being received, have its Windows system banner switched, and have a custom notice style. Sources from the command line and programs are all received, at the level each message asks for; once a source has sent a notice through `brim`, it can be chosen in "Manage sources" under "Command line and programs" and kept off the island or stop being received, and taking it off the list goes back to the default. The notices of [agents](agents.md)' hooks are not listed there.
- Verification codes (Settings › Notices › Mailboxes › Recognize verification codes, on by default): BrimDeck recognizes a code in a notice's title and body on this PC (a Chinese or English keyword with digits or a short letter-and-digit code nearby; order numbers, amounts, phone numbers, dates and links do not count) and offers a "Copy code" button on the island and the notices page, which also shows the code under the text. Recognition goes nowhere online and into no log; the clipboard is written only when that button is clicked, marked so that Windows keeps it out of the clipboard history and cloud sync.
- Hide verification codes (same place, off by default, needs "Recognize verification codes"): when on, the code is hidden with dots on the island and the notices page, a screen reader hears "verification code hidden", and it can only be copied with the button. The encrypted notice history keeps the hidden text, so a code cannot be copied after a restart; switching the setting off restores everything. The recognition rules are ported from xiaotang-daozai (MIT, see ThirdPartyNotices.txt) and prefer missing a code to hiding something that is not one.

## Compatibility (tested)

| Case | Result |
|---|---|
| Windows 11 (26300) | Snapshot readable; change events unavailable; event log mode reads by TrackingId and reconciles the full list periodically and after dismissals; polling remains the fallback |
| Icons of Windows notifications | Packaged apps give their icon; otherwise the application's initial |
| Opening the source application | Packaged apps through the app list; desktop apps by the id registered with their Start menu shortcut; otherwise the details say so |
| WSL Ubuntu 26.04 (systemd session bus, no notification service) | The agent serves; gdbus/notify-send notices show; buttons send `ActionInvoked` and `NotificationClosed` back |
| WSL with another notification service | Watched, with correct notification ids and closes |
| Several monitors (negative coordinates, 125% secondary) | Shows on the foreground window's monitor, placed and scaled correctly |
| 8 built-in themes × notch, capsule, indicator | Each checked by eye |

Cases not tested here (actual behavior on the lock screen) follow the design and may need confirming on your system.
