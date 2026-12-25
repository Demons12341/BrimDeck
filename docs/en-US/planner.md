# Planner

The planner page keeps your events, to-dos and a note for each day in one place: the month calendar is on the left, and the selected day's events, to-dos or note are on the right, switched with "Events / To-dos / Note" at the top right. Everything is stored only on this PC; no calendar service is connected.

The planner page is on by default. Turn it off or resize it under Settings › Expanded view; its other settings are under Settings › Planner › Events and to-dos.

## Month calendar

- The calendar always shows 6 weeks, filled with days of the months before and after. Today's date is bold in the accent color.
- Days with events have a dot under them; an event that spans several days draws a line under the dates from its first day to its last, broken around the other marks of a day. Such events that share days share one line.
- With to-dos set to "Stay on their day", past days with unfinished to-dos show a hollow ring.
- Click the month's title, such as "February 2027", to choose a year and month directly: scroll the years on the left, where a click turns the calendar at once, and click a month on the right, which closes the pop-up. The years to choose from run from 1900 to 2100; the arrows go on month by month past them. The date pickers work the same way.
- Click the arrows beside the title, or turn the mouse wheel over the calendar, to go month by month: down for the next month, up for the one before; on a touchpad each swipe moves one month. Over the calendar the wheel does not switch pages or change the volume.
- Click a day to view it. Once you leave today, "Today" appears beside the title; click it to come back.
- When the panel is narrow, the calendar folds into one week under the date title, with arrows for the week before and after.
- The week can start on Monday, Sunday or Saturday (Settings › Planner › Events and to-dos › Month). For new users it follows their country or region.

### Holidays

A holiday's name stands under its date, cut with "…" where it does not fit; the whole name is in the day's title on the right. When a day has several holidays, the first is under the date and all of them are in the title.

- The holidays are those of the country or region of the chosen time zone. Under Settings › Planner › Events and to-dos › Holidays you can add other countries or regions, or turn holidays off.
- China's days off are marked 休 and its make-up workdays 班, and the day's tooltip says which day of the break it is. Next year's are added by an update after the government announces them.
- The holidays come with BrimDeck and need no network. They cover 2020 to 2050. China's are worked out by BrimDeck and are not limited to those years, while 休 and 班 cover only the years announced (2020 to 2027). Some religious holidays of India, Nepal, Bhutan, Mauritius, Fiji, Guyana and Suriname end in 2035, and Sri Lanka's holidays end in 2027, and those of Guinea-Bissau begin in 2023. Under the dates, the Chinese lunar calendar covers 1901 to early 2101, the Korean one goes up to early 2051 and the Islamic one up to 2077; past those years nothing is shown. They include the holidays of a whole country and those at least half of its states or provinces keep, which the tooltip says are only in parts of the country (naming it when several countries are added); holidays of fewer states or provinces are left out. Islamic holidays are estimated and may differ by a day.
- When the panel is low there is no room under the dates, and holidays show in the title only.

### Calendars

Under Settings › Planner › Events and to-dos › Month:

- **Calendar**: Gregorian, Persian or Buddhist. The month, the date pickers and the date beside the collapsed clock use it. Events already added are not changed, and repeating events follow the Gregorian calendar unless another is chosen (see Repeat under Events).
- **Under the dates**: another calendar's dates in small letters: Gregorian, Chinese lunar (with the solar terms), Korean lunar, Islamic, Hebrew or Persian, or none. The date pickers of events and to-dos show it too.

Both can follow the country or region of the chosen time zone. After an update from an earlier version the calendar stays Gregorian and the week starts on the same day as before; change them in settings if needed.

## Events

- **Two views**: "List" lists the day's events by time, with the time (or "All day"), the title and the first line of the notes; "Blocks" draws them on a timeline that starts an hour before the day's first event, or at 8:00 when there is none. Events that have ended turn gray.
- **Adding and changing**: click "Add event" at the bottom, or an event, and fill in the title, notes, start and end dates and times, or choose "All day". A new event's default length and reminder are set in settings.
- **Repeat**: does not repeat, daily, every weekday, weekly, monthly or yearly. While the month shows the Chinese lunar, Korean lunar, Persian, Islamic or Hebrew calendar, an event can also repeat every month or year by that calendar, such as "Yearly on month 8, day 15 (Chinese lunar)"; the date is worked out from the start date.
  - An event on the 30th falls on the last day of a month that has no 30th. When the start date is the 29th and the last day of its month, "Yearly on the last day of month 12 (Chinese lunar)" can be chosen, which suits Chinese New Year's Eve.
  - An event in an ordinary month appears once, in that month, in a year that also has a leap month of the same number. An event in a leap month appears in the ordinary month of the same number in years without it (the Hebrew calendar's Adar I becomes Adar).
  - These rules are saved with an extension of the iCalendar standard (RFC 7529). A calendar application that does not support it may show only the first time, or not show the event.
- **Deleting a repeating event** offers "This one only", "This one and later ones" or "All of them".
- **Reminders**: choose how long before the event to be reminded; the reminder arrives as a notice on the island, from which you can view the event or be reminded later. How much later is chosen in settings. A reminder missed while BrimDeck was not running or the PC was asleep is listed as an unread notice until the event ends, and not after.

### Time zone

The planner follows Settings › General › Time zone, which is Windows' own by default.

- Events made in BrimDeck name no zone: one at 8:00 stays at 8:00 in the new zone, and reminds by the clock there.
- Events another calendar app wrote with a time zone are converted to the chosen one.
- To-dos and notes have a date only. It does not change; "today" is the day in the chosen zone.

## To-dos

- Type in the box at the bottom and press Enter to add a to-do to the day you are viewing; the date button at the end of the box picks another day, or "Anytime". Anytime to-dos have no date and are listed under every day's to-dos.
- Check a to-do to mark it done. Done to-dos can stay in place, move to the end or be hidden (Settings › Planner › Events and to-dos › To-dos).
- Earlier unfinished to-dos can stay on their day or move to today by themselves. When they stay, use "Change date" on a to-do to move it.
- A to-do can be made an event with "Make event", which opens the event editor; fill in the time and save.

## Note

One note per day, for whatever you want to jot down that day. Type in the note; it is saved a moment after you stop typing. On days with a note, "Note" at the top right has a dot.

Pictures in a note sit in its lines as letters do: a line can hold several pictures, or pictures and words, lined up along their bottom edges, and what does not fit goes on to the next line. Press Ctrl+V in the note to paste a picture at the caret; when part of a web page you copied has pictures in it, its words and pictures are pasted in order and the pictures are downloaded. You can also drag picture files onto the note to place them where the upright line shows. Point at a picture to drag the curve at its lower right corner to resize it, drag the picture to move it elsewhere in the words, or click the × in its upper right corner to delete it; Backspace and Delete remove it as they remove a letter. Click a picture to show it enlarged over the note; click again, press Esc or click the button in its corner to close it. Press Ctrl+Z to undo a deletion, a move or a resize. Ctrl+C and Ctrl+X copy the pictures in a selection along with its words. Pictures added before this version each sit on a line of their own. Larger pictures are scaled down to 1600 pixels on the long side when saved.

## Adding from notices

On the notices page, a notice in which a time is found shows a strip under it with the time and an "Add event" button. Nothing is added until you click it; when several times are found, add each from the "+N" menu. Once added, the strip says the event was added, with "View" to open it on the planner page and "Undo" to delete it.

An ordinary notice with no time found has "Add event" and "Add to-do" among its buttons: the first opens the event editor starting at the next full or half hour, to be saved once you fill in the time; the second adds it to today's to-dos at once. Items added from a notice keep the app and the sender (or the title) they came from and show the app's icon on the planner page; the notice's text is not kept.

- Times are found only on this PC, without going online. With "Find event times in notices" off (Settings › Planner › Events and to-dos › Notices), no times are looked for, and the buttons still add items by hand.
- While the planner page is off, the notices page offers no buttons for events and to-dos and finds no times.
- No times are looked for in the coding agents' sessions on the notices page; a time in a session's name is not marked.

## On the island

With "Planner" turned on for the notch or capsule under Settings › Collapsed view › Show, today's events, to-dos or note show while collapsed; hovering opens the planner page at that item.

- **Mode**: "Auto" shows one kind at a time: an event under way or starting within the hour, today's note, unfinished to-dos, then later events today, skipping any with nothing to show. "All" shows every kind that is turned on.
- **Events**: today's next event, with its time and title or only its time; while it is under way, how long is left.
- **To-dos**: today's unfinished to-dos, as how many are left or the first one's text.
- **Note**: the start of today's note.

These choices are under Settings › Planner › Events and to-dos › Show when collapsed, with a preview at the top of the page.

## Data

- Events, to-dos and notes are saved in the `%LOCALAPPDATA%\BrimDeck\agenda` folder in the standard calendar format (iCalendar, RFC 5545), one `.ics` file each: events in `events`, to-dos in `todos`, notes in `notes`. They are unencrypted so that they can still be read after Windows is reinstalled, and they are not part of the settings backup.
- The folder is laid out in the vdir format, so a sync tool that supports it (such as vdirsyncer) can keep it in step with a CalDAV calendar server both ways. BrimDeck itself signs in nowhere and connects to no server. Other calendars a sync tool puts there (other sub-folders of `agenda`) are shown too. When another program changes the files, BrimDeck reads the change within about a second; if the same item was changed in BrimDeck and not saved yet, BrimDeck's change is kept.
- Events of other calendars that repeat by rules such as "every 2 weeks", "the 2nd Tuesday of each month" or "the last weekday of each month", and single times changed alone in another calendar, show and remind as they are. Such a rule cannot be edited in BrimDeck; editing the rest of the event keeps it.
- When you edit an event another program wrote, BrimDeck changes only what it shows; places, attendees, repeat rules it does not support and the like are kept as they are. Events of other calendars do not remind by default; turn this on under Settings › Planner › Events and to-dos › Reminders. "Move to today" for unfinished to-dos applies only to BrimDeck's own to-dos.
- Files that cannot be read are not shown, and are never changed or deleted; how many there are is shown under Settings › Planner › Events and to-dos › Data.
- Under Data you can open this folder, or export and import. Exporting gives one `.ics` file with everything, which other calendar applications can import; importing takes an `.ics` file or an earlier version's `agenda.json` and merges it with what is there: only what is missing is added, and no existing events or to-dos are deleted.
- An earlier version's `agenda.json` is moved into the `agenda` folder the first time the new version starts, and the file is kept, renamed `agenda.migrated-<time>.json`. If you go back to an earlier version, it reads only `agenda.json` and does not see later changes.
- If the folder cannot be read for a moment (for example, another program has it open), BrimDeck tries again every half minute and writes nothing until it has been read.
