# My Economy Tracker

A portable C# Windows app for monthly budgets, daily activity tracking, goals, and small victories. It uses a dark interface, soft green/orange/red accents, and a little encouragement along the way.

## Run the portable app

1. Extract **MyEconomyTracker-win-x64.zip** into a folder you can write to, such as Documents. Keep all extracted files together.
2. Open **MyEconomyTracker.exe** inside the extracted folder. The .NET runtime is included; no installer or separate runtime is needed.
3. Enter your incomes and budgets. The app creates its **Data** folder beside the executable on first launch.

The target is **Windows 10 22H2 Home/Pro x64 and Windows 11 x64**. Compatibility must be verified on each target before claiming a tested release; see [validation notes](docs/VALIDATION.md).

## Your monthly game plan

- Pick a year and month. Each month has three income fields and seven categories: Fixed expenses, Food, Transport, Pleasure, Clothes, Other, and Savings.
- Set a budget or saving target above each category, then enter up to **20 descriptions and amounts**. Scroll horizontally to see every category and vertically to reach the totals.
- **Copy last month** brings over the previous calendar month's three incomes, budgets and entries for Fixed expenses, Transport, Pleasure and Savings, including savings goal assignments. It asks before replacing existing inputs in those fields. Food, Clothes and Other stay unchanged.
- Click a description or amount once and press **Delete** to clear that cell. While typing, Delete works within the text.
- Click a spreadsheet cell and type, or press F2 to edit. Tab moves between cells. Valid changes save when you leave a field or cell. Red validation outlines mean the amount needs fixing.
- Enter amounts in **SEK**, with a comma or point for decimals. Blank means zero. Amounts must be nonnegative and have no more than two decimals. The maximum per amount is 1,000,000,000 SEK.
- **Free to spend** = total income − expenses − savings. **Budget left** = all category budgets − all entries. **Unallocated income** = income − planned budgets.
- Spending indicators are green above 20% remaining, orange at 0–20%, and red below zero. Extra savings are good: the saving target turns green when met or exceeded. Amounts and text accompany colors.

## Your daily Tracker

- Open **Tracker** beside Monthly budget. Both pages share the selected month and year, and changing months on Tracker keeps it open.
- Enter a name and activity for the first person. Use **Add activity** to track up to **three activities per person**, and **Add second person** for another person with up to three activities of their own. Names and activity titles can be changed each month; renaming preserves that month’s ticks.
- Tick or untick today and past days. Future days stay disabled. Each tick saves immediately; valid setup edits save when you leave a field.
- Each activity has its own checkboxes, progress count, and optional whole-day monthly target from 1 to the month’s number of days. Progress appears in **Your goals**, and an achievement unlocks immediately when that activity reaches its target. Corrections and target changes recheck only the affected achievement, independently of **Finish month**.
- Clear an activity’s target to track it without a goal. This removes its goal and achievement while keeping its ticks and the other activities. Use **Edit goal** on a Tracker goal to return to its month’s Tracker.
- Use **×** beside an activity to remove it from the selected month. The confirmation names the activity, person, and month before deleting its ticks, target, and achievement; **Cancel** or closing the confirmation keeps them. Removing the last activity keeps the person’s name and leaves a fresh empty activity field.
- The first time you open a month’s Tracker, it copies names, activities, and optional targets from the latest earlier month with named tracking people. Copied targets are capped to the new month’s length, and ticks start unchecked. With no earlier setup, start by entering a name and activity.
- Each initialized month keeps its own setup and history. Later edits to earlier months do not overwrite it. A target capped to 28 days will copy forward as 28 until you change it.

## Goals and achievements

Create a financial goal on **Your goals**, choose a reward, and optionally select a PNG, JPEG, or BMP image (up to 10 MB). The app copies the image into its Data folder, so the original file can move later. Daily activity goals are created by setting targets on **Tracker**.

- **Ongoing saving:** assign entries in the Savings category to this goal. Only those assigned amounts count, across all months. Use separate entries to divide money between goals. Unassigned savings still reduce spendable money.
- **Monthly saving:** measures all saving entries in the selected month, including amounts assigned to ongoing goals. It measures the month's habit while an ongoing goal measures a particular fund.
- **Monthly spending limit:** measures one expense category or all six expense categories. Savings are excluded. Spending at or below the limit qualifies once the month is finished.
- **Monthly Tracker:** counts checked days for one person and activity in one month. It displays progress in days and earns its own monthly achievement.

Saving achievements unlock immediately at the target. Click **Finish month** when all expenses are entered to evaluate spending goals. You can correct a finished month; affected achievements are rechecked automatically. **Reopen month** removes that month's spending achievements until it is finished again.

The achievement page shows each reached goal, reward, image, and achievement date. Dates remain unchanged while the goal stays achieved. If a correction removes an achievement and it is later earned again, the new achievement receives the new date. Deleting a goal removes its achievement and leaves the saving entries unassigned.

Rewards are personal notes and do not change balances. Financial goal progress tracks money entered, rather than a connected bank account balance.

## Back up, restore, or move

Use **Back up data** to save a `.metbackup` file outside the Data folder. It contains the database, goal images, and format information. Keep a copy somewhere separate from the app.

**Restore backup** validates the archive before replacing data and keeps the previous Data folder beside the app as `Data.before-restore-…`. An invalid archive leaves current data intact. Close other copies before managing files manually.

To move the app, close it and move the **whole portable folder**, including Data. For an update, close the app, back up your data, and copy new app files into the existing folder while keeping Data. Do not run multiple copies against the same Data folder. The app prevents a second instance of the same portable folder.

This version reads the original budget data and backups, using empty daily tracking defaults. Single-activity Tracker data and backups also load: each person’s original activity becomes their first activity, with ticks, targets, goals, and achievement dates preserved. New saves use data format 3, which older app versions cannot read. Keep a backup made with the older app if you need to return to it.

## Build and check

Requires the **.NET 10 SDK** and Windows desktop targeting support. From the repository:

```powershell
dotnet build MyEconomyTracker.sln -c Release -m:1
dotnet run --project tests/MyEconomyTracker.Checks -c Release
dotnet run --project tests/MyEconomyTracker.DesktopChecks -c Release
.\scripts\Publish-Portable.ps1
```

The publish script runs the checks, creates a self-contained x64 release, and writes the ZIP under `dist`. It refuses to overwrite a release folder containing Data. Keep its explicit runtime and NuGet versions current when servicing the app.

The solution separates **Core** (money and goal rules), **Storage** (SQLite transactions, images, and backups), **App** (WPF screens), and **Checks** (executable regression and WPF component checks). Data is stored as a versioned state document inside SQLite, with transactions covering edits and achievement reconciliation. Desktop checks also render page previews under `.artifacts/desktop-checks`.
