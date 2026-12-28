# Export connectors

A connector is somewhere your hours go. You add it on the export page, give it a name and pick a format:

| Format | What happens |
| --- | --- |
| **API** | Your own program reads the hours from Feierabend and enters them somewhere else |
| **Excel/CSV** | Feierabend saves a table in a folder |
| **JSON** | Feierabend saves the days in a folder, in the same form as the API |

You can have several with the same format. Each has its own days, checks and rounding, and remembers on its
own what it was given.

Everything stays on your computer. Feierabend never sends hours anywhere. If they have to go to a website
or a server, that is the job of your program.

- [Days and reminders](#days-and-reminders)
- [Days and reminders](#days-and-reminders)
- [Files](#files)
- [Your own program](#your-own-program)
- [A complete example in C#](#a-complete-example-in-c)
- [Moving from Toggl](#moving-from-toggl)
- [Reference](#reference)

## Days and reminders

- **Days:** every week, every second week, the first or last workday of the month, a fixed day of the
  month or every workday, also combined. When such a day is a holiday or a day off, it moves to the
  workday before or after, or is skipped.
- **Before you send:** the page shows what is missing, such as a clock-out, a break or a cost centre,
  and you can fix it right there. A day you change later shows up again.
- **Reminders:** a small sun next to *Export* says that something is due. When you clock out on an export
  day, the page opens by itself. You can switch that off under **Settings, Reminders**.

*Just export once* saves any week or month without setting anything up.

## Days and reminders

- **Days:** every week, every second week, the first or last workday of the month, a fixed day of the
  month or every workday, also combined. When such a day is a holiday or a day off, it moves to the
  workday before or after, or is skipped.
- **Before you send:** the page shows what is missing, such as a clock-out, a break or a cost centre,
  and you can fix it right there. A day you change later shows up again.
- **Reminders:** a small sun next to *Export* says that something is due. When you clock out on an export
  day, the page opens by itself. You can switch that off under **Settings, Reminders**.

*Just export once* saves any week or month without setting anything up.

## Files

1. On the export page, choose **Excel/CSV** or **JSON**.
2. Pick the days on which you export, or *No fixed days*.
3. Check the name and the folder, and press *Done*.

*Export* saves everything that wasn't exported yet in one file, such as
`feierabend-2027-01-11-2027-01-14.csv`. A file that is already there is never overwritten. If you change a
day later, it shows as changed and is part of the next file.

The table has a row for each project and day, with the date, project, cost centre, hours and minutes. It
uses the separators of your computer, so Excel opens it with a double click.

## Your own program

1. On the export page, choose **API**, pick your days and give the connector a name.
2. Under *Your program*, choose the file. On Windows that can be an `.exe`, `.bat`, `.cmd`, `.ps1` or `.py`.
3. Press *Sync*.

Feierabend then starts your program, and your program does this:

1. It reads the address and its key from the environment.
2. It asks for the days to enter: `GET /days/ready`
3. It enters a day.
4. It reports that day: `POST /days/sent`. The day changes to *Sent* right away.
5. It goes on with the next day.

| Variable | Content |
| --- | --- |
| `FEIERABEND_URL` | The address, `http://127.0.0.1:8767` |
| `FEIERABEND_KEY` | The key of this connector |

**Report every day as soon as it is entered.** If your program stops halfway, the finished days stay sent
and the next *Sync* only gives it the rest.

### What you see while it runs

- The last line your program prints is shown below the button, for example `Entering 14 January`.
- When it ends with exit code 0, all is well. If it didn't report every day, Feierabend says so.
- With any other exit code, Feierabend shows what your program wrote to the error output, or else its last
  line. An indented stack trace is skipped.
- Print in UTF-8, or umlauts look wrong.

There is no console window, so your program can't ask questions in one. A browser window it opens is
visible as usual.

### Running it by itself

Your program can also run without Feierabend starting it, for example from a terminal or on a schedule. The
steps are the same. *Copy key* in the settings of the connector gives you the key, and Feierabend has to be
running:

```powershell
$env:FEIERABEND_KEY = "your key"
.\MyProgram.exe
```

In that case nobody presses *Sync*, but the days still show as sent when your program reports them. The
Flatpak can't start other programs, so there you always do it this way.

The key makes sure that only programs you gave it to can read your hours, so don't put it into a repository.
*New key* makes the old one useless.

## A complete example in C#

[docs/example](example) has a small console program with everything around the entering: reading the days,
reporting them and telling you what went wrong. Copy the folder and try it:

```powershell
$env:FEIERABEND_KEY = "your key"
dotnet run -- --try
```

With `--try` it prints what it would enter, and changes nothing. After that, fill in `Enter`, build an
`.exe` and choose it on the export page:

```powershell
dotnet publish -c Release -o publish
```

### Entering the hours with Playwright

Add the package with `dotnet add package Microsoft.Playwright`. `Enter` gets a day with its hours per cost
centre, so with Playwright it could look like this. The address and the labels are made up:

```csharp
using var playwright = await Playwright.CreateAsync();
// Its own folder keeps you signed in between two runs.
var profile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyProgram");
await using var browser = await playwright.Chromium.LaunchPersistentContextAsync(profile, new() { Headless = false });
var page = await browser.NewPageAsync();

async Task Enter(Day day)
{
    await page.GotoAsync($"https://times.example.com/day/{day.Date:yyyy-MM-dd}");
    foreach (var booking in day.CostCentres)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = "Add row" }).ClickAsync();
        await page.GetByLabel("Cost centre").Last.FillAsync(booking.CostCentre ?? "");
        await page.GetByLabel("Hours").Last.FillAsync((booking.Duration / 3600m).ToString("0.00"));
    }
    await page.GetByRole(AriaRole.Button, new() { Name = "Save" }).ClickAsync();
    // Wait until the page says that it is saved. Only then may the day be reported.
    await page.GetByText("Saved").WaitForAsync();
}
```

- Playwright needs its browser once: run `playwright.ps1 install chromium` in the output folder. With
  `Channel = "msedge"` next to `Headless` it uses the Edge that is already there.
- Sign in by hand the first time. The folder in `profile` keeps you signed in.
- A day that changed is given to you again with all its hours. Replace what is there, and don't add to it.

## Moving from Toggl

The fields have the same names as in the [Toggl Track API](https://engineering.toggl.com/docs/track/), so
a program that reads Toggl needs few changes:

| Toggl | Feierabend |
| --- | --- |
| `https://api.track.toggl.com/api/v9` | `http://127.0.0.1:8767` |
| Basic authentication with the API token | `Authorization: Bearer` and the key |
| `GET /me/time_entries?start_date=…&end_date=…` | `GET /entries?from=…&to=…`, where both days are included |
| `GET /me/time_entries/current` | `GET /running` |
| `GET /me/projects` | `GET /projects` |
| Looking up the cost centre of a project | `cost_centre` is part of every entry and project |
| Adding up entries per day and cost centre, and rounding | `cost_centres` in `GET /days/ready` |
| Remembering which days were entered | `POST /days/sent` |

The quickest way is to keep the part that enters the hours, and to replace everything before it with
`GET /days/ready`.

## Reference

Every request needs the key of a connector:

```
curl -H "Authorization: Bearer YOUR_KEY" http://127.0.0.1:8767/days/ready
```

| Request | Answer |
| --- | --- |
| `GET /days/ready` | The days this connector should enter now, oldest first |
| `POST /days/sent` | Tells Feierabend which days are entered |
| `GET /days?from=…&to=…` | All finished days, also those that were sent |
| `GET /entries?from=…&to=…` | All entries, newest first, also of a day that isn't finished |
| `GET /running` | The running entry, or `null` |
| `GET /projects` | All projects with their cost centres |

`from` and `to` are dates such as `2027-01-31`, and both days are included. Without them you get the last 30
days. A period can have at most 400 days. Times can only be changed in the app. The address answers as long
as Feierabend is running and has a connector with the format API. Other computers and web pages can't use it.

### Days

```json
[
  {
    "date": "2027-01-11",
    "start": "2027-01-11T07:00:00+00:00",
    "stop": "2027-01-11T16:00:00+00:00",
    "duration": 30600,
    "time_entries": [],
    "breaks": [
      { "id": 7399770720, "start": "2027-01-11T11:00:00+00:00", "stop": "2027-01-11T11:30:00+00:00", "duration": 1800 }
    ],
    "totals": [
      { "project_id": 2, "project_name": "Project A", "cost_centre": "1234", "duration": 30600 }
    ],
    "cost_centres": [
      { "cost_centre": "1234", "duration": 30600 }
    ],
    "revision": "5f0c1a2b3c4d",
    "status": "new",
    "ready": true
  }
]
```

- Times are in UTC and `duration` is in seconds.
- Only days with a clock-out are included. If you chose *Count up to Feierabend*, an export day is also
  there while you are still at work, up to the time you will probably leave.
- `duration` is the time at work without breaks.
- `time_entries` has the entries of the day, as below.
- `totals` has the hours per project, and `cost_centres` the hours per cost centre. Both have the rounding of
  the connector and add up to the whole day, rounded.
- `cost_centre` is the one that was valid on that day, or `null`.
- `status` is `new`, `sent`, or `changed` when the hours changed after the day was sent.
- `ready` is `true` when the day should be entered now: it isn't sent yet and no cost centre is missing.
  `GET /days/ready` has only these, from the first day of the connector on.

### Report days as sent

`POST /days/sent` with the `revision` you got with each day:

```json
[{ "date": "2027-01-11", "revision": "5f0c1a2b3c4d" }]
```

The answer is `{ "marked": 1 }`. The days count as sent for the connector whose key you use, and for no
other. If the hours changed in the meantime, Feierabend shows the day as changed.

### Entries

```json
{
  "id": 7399770490,
  "project_id": 2,
  "project_name": "Project A",
  "cost_centre": "1234",
  "start": "2027-01-11T07:10:00+00:00",
  "stop": "2027-01-11T10:23:00+00:00",
  "duration": 11580
}
```

- The other fields of a Toggl entry, such as `description` and `tags`, are there but empty.
- A running entry has no `stop` and a `duration` of -1.
- Time without a project is an entry of the project *General*. Breaks are not entries.

### Errors

An error has a text that says what is wrong, and one of these statuses:

| Status | Meaning |
| --- | --- |
| 400 | A date or the list of days is wrong |
| 401 | The key is missing or doesn't belong to a connector |
| 403 | The request came from a web page |
| 404 | There is no such address |
| 405 | `GET` and `POST` are mixed up |

If the port 8767 is already in use, the settings of the connector say so.
