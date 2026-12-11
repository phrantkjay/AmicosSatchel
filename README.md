# Amico's Satchel

A Dalamud plugin for Final Fantasy XIV that bundles small quality-of-life features into one plugin. Type `/satchel` (or use the plugin's button in the plugin installer) to see every feature and turn each one on or off.

## Installing

1. In game, type `/xlsettings` and open **Experimental**.
2. Under **Custom Plugin Repositories**, add this link, tick **Enabled** and press **Save**:

   ```
   https://raw.githubusercontent.com/phrantkjay/AmicosSatchel/main/repo.json
   ```

3. Type `/xlplugins`, search for **Amico's Satchel** and install it.
4. Type `/satchel` and switch on the features you want.

The buttons beside the search box show the features as cards, a compact list, tiles or a sidebar. The ⚙ button has the satchel's theme, its layout and what it turns into when you minimise it.

For the live map: switch on **Amico's Second Sight**, open its settings and click **Download Second Sight**. The map downloads from this repository's releases, is checked before use, and keeps itself up to date.

## Features

### Tails of Chance

Shows your odds of finishing Wondrous Tails inside the journal, under the seal prompt:

- The exact chance of finishing with 1+, 2+, and 3+ lines from your current seals
- What a shuffle would give you, with your odds colored green (better than a shuffle) or red (worse) whenever you can shuffle

A finished journal holds 9 seals, and each new seal lands on a random empty square. Every 9-seal board that contains your current seals is equally likely, so the plugin lists all 11,440 possible finished boards once and counts the ones that match yours.

A shuffle rearranges your seals at random, and the remaining seals then land at random too. Together that is the same as drawing a completely random finished board, so the shuffle figure is a single exact value (58.46% / 10.56% / 0.21%) no matter how many seals you have.

### Amico's Second Sight

A live map of your zone to keep on a second screen. The module feeds the Amico's Second Sight desktop app: turn it on in `/satchel`, then start the app (the module's settings have an **Open Second Sight** button once the map has connected once).

- Sends your zone, position and facing, nearby players, NPCs, monsters and objects, party members, FATEs, Critical Engagements (Occult Crescent and Bozja), quest and event markers, the map flag and your deciphered treasure map
- In a deep dungeon, sends your floor, the cairns' progress, your pomanders, the rooms you've revealed, coffers, and traps once they're revealed (hidden traps are never sent)
- Can open the map for you when the game starts
- Only reads game state, except for what you ask of it from the map: setting your map flag, and teleporting (off until you allow it)
- Talks to the app over a local named pipe; nothing leaves your PC
- `/secondsight` prints your zone, position and whether the map is connected

### FC Command Center

A dashboard for Free Company officers and members. Open it with `/fcc` (add a tab name to jump to it, such as `/fcc tasks`).

- **Calendar**: FC events by month, one-off or repeating every week or two, shown in your own time zone, with chat reminders before they start. Everyone can reply Going, Maybe or Can't go, and officers see the headcount by role (tanks, healers, DPS). Once an event starts, officers can tick off who was there; anyone in your party when it starts is ticked for you
- **Announcements**: news for members, with pinning, expiry dates and a "new" marker for what you haven't read
- **Tasks**: officer task assignments with an assignee, due date, priority and status
- **Company actions**: what's running now and how long it has left, plus the planned rotation with stock counts and the next one to activate
- **Chest**: what the FC chest held when it was last opened, added up across pages, with notes per item and a warning when something drops below its minimum. Also logs the FC's gil over time and what went in and out of the chest between readings
- **Workshop**: submersible and airship return times, a log of what each voyage brought back, and workshop projects with every phase's materials filled in from the game, checked against the chest, and a note of who's bringing what. A **Getting started** guide walks an FC through its first vessel (see below)
- **Members**: the FC roster with each member's rank, when they were last seen online, how many events they came to in the last 30 days, a filter for inactive members, and private officer notes. Officers can set promotion rules (such as "Recruit to Member after 14 days in the FC") and see who's due. The roster also fills the name pickers for tasks, hosts and project leads

#### Getting started with the workshop

The Workshop tab opens with a step-by-step guide for FCs that have never used the company workshop. Each step ticks itself off from what the game shows, and any step the game can't confirm can be ticked by hand:

1. **FC rank 6**: needed to buy land, and to buy Ceruleum Tanks and Flight or Dive Credits with company credits
2. **An FC house**: any size works
3. **The company workshop**: bought at the entrance to the private chambers inside the FC house. Ticks off the first time you step inside
4. **The first blueprint** (submersibles only): made at the schematic board, with the materials it needs checked against the FC chest and your bags
5. **The four parts**: each one's materials across every phase, what the chest is short of, and a button to track it as a project. Airships start with Bronco-type parts, which need no blueprint; submersibles start with Shark-class parts
6. **Registering the vessel**: the Flight or Dive Credits it needs, and how many you have
7. **The first voyage**: the Ceruleum Tanks it needs, and where a rank 1 vessel can go
8. **Routes for your rank**: each vessel's destinations with the rank and tanks they need, and for submersibles which sectors the FC has found and surveyed. Also where to go to unlock room for the next vessel
9. **Repairs**: how many Magitek Repair Materials a full repair of each vessel takes, against what you have
10. **Upgrades**: the next class of parts each vessel can take, the rank it opens at, and its blueprint's materials

Part recipes, ranks, tanks per destination and repair costs all come from the game's own data, so they stay right after patches. The game doesn't show part condition or which Sea of Clouds sectors have been found, so the guide says when to check the voyage control panel instead.

Chat alerts (each can be turned off in the module's settings, with an optional sound):

- An event is about to start
- A submersible or airship is back
- A company action is about to end, naming the next one in your rotation
- On login: new announcements, tasks assigned to you and overdue tasks, and for officers, members due for promotion

The game data is read-only and only fills in when you open the matching window in game: the FC chest, the workshop's voyage control panel, or the Free Company window's Members tab (which also fills in ranks). The FC's rank, whether it owns a house, your party and the items in your bags are read as you play.

#### Sharing

Everything is saved on your PC, one file per Free Company. To share it, an officer copies a **share code** from the Share tab and posts it in the FC's Discord or a DM. Members paste it into their own Share tab. Each item keeps its own last-change time, so the newer change wins item by item, deletions carry over, and pasting the same code twice is harmless. Member codes leave out the chest contents and roster unless the officer ticks them.

Members send their event replies back the same way: **Copy my reply code** holds only their own replies, for an officer to paste in.

The Share tab can also copy a Discord post with this week's events (as Discord timestamps, so everyone sees their own time zone) and pinned announcements, and save the events as an `.ics` calendar file for Google Calendar, Outlook or Apple Calendar.

#### Posting to Discord

An officer can paste a Discord channel's webhook link into the module's settings (in Discord: channel settings, Integrations, Webhooks). The weekly post and each announcement then get a **Post to Discord** button that posts straight to that channel. This is off until a link is added. The link stays on that PC and never goes in share codes. Nothing is sent until someone presses a Post button, and posts never ping anyone.

Members who only read the board can turn off **Officer tools** in the module's settings.

### Housing Companion

The personal side of housing, for every character on your PC. Open it with `/housing` (add a tab name to jump to it, such as `/housing garden`). It goes well with PaissaHouse: PaissaHouse finds open plots, and the Housing Companion keeps track of the ones you enter and the houses you keep.

- **Lottery**: where the lottery is right now (entry or results period) and when each phase ends, in your own time. Add the plots you enter: press **Add entry** and click the plot's placard, and its location, size, whether it's for individuals or Free Companies, price, number of entries and drawing time fill in on their own (or type them in yourself). Each one shows where it stands: waiting, results out, claim it by a set time, or collect your refund. **Check PaissaDB** fills in how many entries each plot has, and its size and price
- **Estates**: your private estates, Free Company estates, apartments, private chambers and shared estates, found when you log in on each character. Going inside counts as a visit, and each estate shows its auto-demolition timer: how long until 45 days pass without one. When an estate is at risk, a warning banner appears at the top of the Overview
- **Garden**: your garden patches and flowerpots, what's planted in each bed and when, when to tend next and when each crop will be ready. Growth times are remembered per seed
- **Dates**: housing dates of your own, once or repeating, with a chat reminder
- **Checklists**: ready-made lists for before the lottery, after winning, after losing, moving out, a gardening round and keeping the house standing, or your own
- **Overview**: everything coming up across the tabs, most pressing first

Chat alerts (each can be turned off in the module's settings, with an optional sound):

- The results are out for a plot you entered, and a reminder to claim one you won before the results period ends
- A new entry period has started, and entries close soon without one from you (when you tell it you're looking for a plot)
- You haven't gone inside an estate for a while
- A garden bed needs tending, or a crop is ready to harvest
- A date of your own is coming up
- On login: anything above that's waiting for you

The lottery runs on one nine-day schedule for every world (five days of entries, four of results), so the plugin works it out without asking the game. If maintenance ever shifts it, set the real time from the in-game Timers window, or use PaissaDB's time when it disagrees.

The game data is read-only: owned estates, whether you're inside one, and what a vacant plot's placard says when you open it. Everything is saved on your PC. PaissaDB is only contacted when you press **Check PaissaDB**, or every so often if you turn that on, and only for the worlds you entered on.

### StackAssist (beta)

Opens whole stacks of Venture Coffers, Materiel Containers, Triple Triad card packs and other reward containers, and keeps track of what they gave you. Right-click a stack in your inventory to start, or type `/stackassist`.

- Uses one item at a time and waits for the game to confirm each one. It only starts when you tell it to, and pauses in combat, when your bags are full or when the game asks you something
- A queue for several item types, with pause, skip and stop
- A loot summary for each run, history, and drop statistics from your own openings

It needs the standalone StackAssist plugin turned off; only one can run at a time. Third-party tools are against the game's terms of service, and features that use items for you carry more risk than ones that only show information, so use it at your own risk.

## License

Copyright (c) 2026 Phrantk Amico. Source available under the [PolyForm Strict License 1.0.0](LICENSE).

You may install and use this plugin for personal, noncommercial purposes. You may not copy, modify, redistribute, or build on this code or its builds without written permission from Phrantk Amico.
