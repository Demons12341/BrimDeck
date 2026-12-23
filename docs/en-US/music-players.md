# Supported players

The music page and the collapsed view show the song that is playing and offer playback controls. A title that fits stays still; one that does not (the longer the equalizer, the less room the title has) scrolls, as on the collapsed view. With animation off it does not scroll, and hovering shows the whole title. What is available depends on the player:

| Player | Shown | Controls |
| --- | --- | --- |
| NetEase Cloud Music | Track, cover, progress | With SMTC on: play, pause, previous and next<br>With full control: also seeking, playback modes (shuffle, repeat all, repeat one), and liking or unliking the current song |
| QQ Music | Track, progress | Play, pause, previous, next and seeking |
| Apple Music | Track, cover, progress | Play, pause, previous and next<br>With full control: also seeking, shuffle on or off, and the repeat mode |
| KuGou Music | Track, cover<br>With full control: also the actual progress | Play, pause, previous and next |
| Soda Music | The track, cover and progress the player shares with Windows media controls; Soda Music's own word-by-word lyrics come first | Play, pause, previous and next, seeking |
| Bodian Music | Track, cover, progress (worked out from the time played); Bodian Music's own word-by-word lyrics come first<br>With full control: a seek in Bodian Music also moves the progress in BrimDeck | Play, pause, previous and next<br>With full control: also seeking |
| Other players | The track, cover and progress the player shares with Windows media controls | The play, pause, previous, next and seeking the player supports |
| Cloudy | Track, progress and artwork supplied by the system media session | Play, pause, skip and seek through SMTC. Full control adds four playback modes and liking or unliking the current track |

"Other players" are players that use Windows media controls, that is, players that appear in the media card of the Windows volume flyout while they play.

## NetEase Cloud Music

- **By default**: the track, cover and progress are shown without any setup. The progress is an estimate.
- **With SMTC on**: in NetEase Cloud Music, open 设置 › 系统 and turn on 开启 SMTC (the NetEase client is in Chinese). You can then play, pause and change tracks from BrimDeck.
- **Full control**: select Enable full control on the music page and confirm; NetEase Cloud Music restarts. It then shows the actual progress, and you can seek and switch playback modes (shuffle, repeat all, repeat one). While NetEase Cloud Music is signed in and online, a heart also appears right of the controls: select it to add the current song to your liked songs, and again to remove it; a heart selected in NetEase Cloud Music shows in BrimDeck too. Starting NetEase Cloud Music the normal way returns it to normal mode. SMTC and normal mode offer no liking, because Windows media controls have no command for it.

Full control needs NetEase Cloud Music to open a local debugging port, which carries some risk while it is open. Read [Data and privacy](privacy.md#netease-cloud-music-full-control) before you turn it on.

- **Always on**: turn on Always enable full control in Settings › Players › NetEase Cloud Music and confirm; NetEase Cloud Music restarts once. This changes 2 places in the `libcef.dll` in its install folder; after that, NetEase Cloud Music starts with full control every time, whatever starts it, with nothing to enable again. Turning the switch off restores the file; it does not close NetEase Cloud Music, which returns to normal mode at its next start. While the switch is on, if an update replaces the file, BrimDeck changes it again and restarts NetEase Cloud Music once.
- When NetEase Cloud Music is installed in a folder that needs administrator rights, such as `C:\Program Files`, Windows asks for them to change the file.
- To enable it just once instead, select Enable full control on the music page.

## Apple Music

- **By default**: the track, cover and progress are shown, and you can play, pause and change tracks.
- **Full control**: select Enable full control on the music page and confirm. You can then seek, turn shuffle on or off, and switch the repeat mode (off, repeat all, repeat one). These work by operating the buttons and the progress bar in the Apple Music window through Windows UI Automation, so they need the Apple Music main window; while that window is not minimized, using them brings it to the front. Full control lasts until BrimDeck restarts; with Always enable full control on under Settings › Players › Apple Music, BrimDeck enables it every time it starts.

## KuGou Music

- **By default**: check "支持系统播放控件，如锁屏界面" (support system playback controls) in KuGou's 设置 › 常规设置 › 播放 (Settings › General › Playback); the track and cover are then shown, and you can play, pause and change tracks. Without it and without full control, BrimDeck cannot see KuGou. KuGou does not share its progress with Windows, so no progress is shown and the lyrics cannot follow the song.
- **Full control**: the actual progress and a larger cover are shown, the lyrics follow the song, and KuGou's own lyrics are used first. Full control does not need the option above. KuGou offers no way to set the position, so seeking is still not possible.
- **Turning it on and off**: turn on Always enable full control in Settings › Players › KuGou Music, or select Enable full control on the music page in normal mode, and confirm; KuGou restarts once. Full control needs 9 bytes of `libcef.dll` in KuGou's installation folder changed; after that, KuGou starts with full control every time, however it is started. Turning the switch off restores the original file without closing KuGou, which returns to normal mode at its next start. While the switch is on, BrimDeck changes the file again after a KuGou update has replaced it, and restarts KuGou once.
- When KuGou is installed in a folder that needs administrator rights, such as `C:\Program Files`, Windows asks for them when the file is changed.
- BrimDeck reads and writes only these 9 places. A file that tools such as LyricsWall changed the same way is used as it is; one they changed in part gets only the remaining places written when full control is turned on. If another tool changed any of these places to something else, BrimDeck leaves the file alone; if KuGou's debugging port is opened some other way, BrimDeck connects to it.

Full control makes KuGou open a local debugging port. Read [Data and privacy](privacy.md#kugou-music-full-control) before you turn it on.

## Soda Music

No setup is needed. Soda Music uses Windows media controls itself, and BrimDeck reads the track from them and controls playback through them. While it plays, BrimDeck reads Soda Music's play queue file on this PC to find the number of the song that is playing, asks Soda Music for that song's word-by-word lyrics, and uses them before the other lyrics sources; see [Data and privacy](privacy.md) for what is read.

## Bodian Music

- **By default**: no setup is needed. Bodian Music does not use Windows media controls, so BrimDeck reads the log it writes on this PC to show the track, cover and progress, and asks Kuwo for the song's word-by-word lyrics by its number, using them before the other lyrics sources; see [Data and privacy](privacy.md) for what is read. Play, pause, previous and next go through Bodian Music's own media key shortcuts. Bodian Music does not log seeking, so after you seek in Bodian Music, the progress and lyrics in BrimDeck are off until the next song.
- **Full control**: turn on the switch in Settings › Players › Bodian Music, or select Enable full control on the music page. BrimDeck then reads the progress bar in Bodian Music's window through the Windows accessibility interface: when you seek in Bodian Music, the progress and lyrics in BrimDeck follow, and you can also seek in BrimDeck, which sends one click to that point of the progress bar. The click does not move the mouse pointer or bring Bodian Music to the front, and it also works while the window is minimized or closed to the tray.
- Bodian Music running as administrator (for example the copy its installer opens when it finishes) can be shown but not controlled; open it again the normal way.
- The “波点音乐” that Kuwo publishes in the Microsoft Store is the Android app running through Tencent's app store (应用宝), which is not supported yet.

## Opening a player while nothing plays

The music page shows icons for installed players above “Nothing is playing”. It supports NetEase Cloud Music, QQ Music, KuGou Music, Soda Music, Bodian Music, Apple Music and Cloudy. Select an icon to open the player, even with full control turned off. BrimDeck sends no playback command. The player's own settings determine whether it resumes the last song or starts playing.

A player added under **Settings › Players › Other players** gets an icon here too. The icon goes away once its program is no longer on the PC.

When no player is found and none was added, the page shows the plain message as before.

## Cloudy

Turn on **Enable full control** under **Settings › Players › Cloudy**, or enable it on the music page while Cloudy is playing. Playback, skipping and seeking use Cloudy's Windows media session (SMTC). The panel enables each control when the session offers it.

Full control uses Cloudy's local interface to sync the heart and playback mode when available. Both work even when the lyrics page hides its controls or Cloudy is minimized or in the tray. Changes in Cloudy also appear in the panel. The heart appears when you are signed in and the track supports likes.

For commands missing from older versions of Cloudy, BrimDeck uses Windows accessibility controls. If the layout hides a button, widen Cloudy's main window or bring the playback controls back into view.

If Cloudy cannot be connected or its version is not supported, the reason appears under **Settings › Players › Cloudy**. The track and playback controls still work through the system media session, and lyrics are searched by song metadata.

With full control and lyrics enabled, BrimDeck prefers lyrics for the exact NetEase song ID reported by Cloudy, including for local files matched to a NetEase track. For tracks without a NetEase ID, BrimDeck searches by song metadata.

## Several players and ignored apps

- When several players are playing or paused, switch between them or pin one in the source menu at the top right of the music page.
- Add apps you do not want shown under Settings › Players › Playback sources › Ignored apps. While an ignored app plays, the panel does not show its song and the source menu does not list it. Ignoring a browser ignores playback in all of its pages.

## Adjusting the lyrics timing

When the lyrics run behind or ahead of the singing, adjust them for each player: open the player's row under Settings › Players, then drag the Lyrics timing slider toward Earlier or Later, or type the seconds.

- The number is exact to 0.01 s, up to 3 s; a positive number shows the lyrics earlier and a negative one later. The − and + buttons move it by 0.05 s.
- Apple Music's lyrics are 0.2 s earlier by default, the other players' 0 s. A button that restores the default appears beside Lyrics timing while the number is another one.
- The setting applies to every song in that player. It moves the lyrics only, not the playback position.
- While a song from that player is playing, its current line shows underneath and follows each change at once.
- For a player that is not listed, click Add player beside Other players and choose an app that is playing or browse for an executable. The music page can then open it too while nothing plays. A browser uses one setting for all its pages.
- When a player does not report its progress, its lyrics cannot follow the song and the setting has no effect.

## Quick actions

On the music page, drag with the mouse to the left, right, up or down, or swipe left or right with two fingers on a touchpad, to go to the previous or next song, switch players, play or pause, or change the volume. The action for each direction is chosen under Settings › Quick actions.

There are two kinds of volume actions. Volume up and Volume down change the system volume. Player volume up and Player volume down change only the current player's volume, which is the app's volume in the Windows volume mixer; the system volume stays the same. Windows keeps an app's volume for each output device separately; only the device the player is using changes, and its volume on other devices stays as it was. A drag changes the volume continuously as the mouse moves; a two-finger swipe changes the player's volume by 10%. All pages in a browser share one volume. A player that has not played any sound since it started may have no volume to change yet.
