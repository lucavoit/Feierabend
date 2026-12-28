# Export interface

A program on the same computer can read your times from Feierabend, for example a helper that enters
them somewhere else. The answers have the same field names as the
[Toggl Track API](https://engineering.toggl.com/docs/track/), so a program that reads Toggl needs few
changes.

The easiest way is to choose your program on the export page, under **Your own program**. Then Feierabend
starts it when you press *Sync*, shows each day as sent when the program reports it, and tells you when the
program ends with an error. The program finds what it needs in its environment:

| Variable | Content |
| --- | --- |
| `FEIERABEND_URL` | The address of the interface, `http://127.0.0.1:8767` |
| `FEIERABEND_KEY` | The key |
| `FEIERABEND_DAYS` | The days to enter, such as `2027-01-11,2027-01-12` |

On Windows that can be an `.exe`, `.bat`, `.cmd`, `.ps1` or `.py` file. The Flatpak can't start other
programs, so there you start yours yourself.

A program can also run on its own. Switch the interface on under **Settings, App, Export interface**, and
copy the key from there. The key makes sure that only programs you gave it to can read your times. Send it
with every request:

```
curl -H "Authorization: Bearer YOUR_KEY" "http://127.0.0.1:8767/days?from=2027-01-01&to=2027-01-31"
```

The interface can't be reached from other computers, and it only reads. Times are changed in the app.

| Request | Answer |
| --- | --- |
| `GET /days?from=…&to=…` | Finished days with their entries, breaks and hours per project |
| `POST /days/sent` | Tells Feierabend which days your program has entered |
| `GET /entries?from=…&to=…` | All entries, newest first, also of a day that isn't finished |
| `GET /running` | The running entry, or `null` |
| `GET /projects` | All projects with their cost centres |

`from` and `to` are dates, and both days are included. Without them you get the last 30 days.

## Days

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
- `totals` has the hours per project, with the rounding chosen on the export page. They add up to the
  whole day.
- `cost_centre` is the one that was valid on that day, or `null`.
- `status` is `new`, `sent`, or `changed` when the hours changed after the day was sent.
- `ready` is `true` when the day should be entered now: it isn't sent yet and nothing is missing, such as a
  cost centre.

## Report days as sent

`POST /days/sent` with the `revision` you got with each day:

```json
[{ "date": "2027-01-11", "revision": "5f0c1a2b3c4d" }]
```

If the hours changed in the meantime, Feierabend shows the day as changed.

## Entries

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

## Errors

An error has a status such as 400, or 401 for a wrong key, and a text that says what is wrong.

## Example

A helper in Python that needs no packages. Choose it on the export page:

```python
import json, os, urllib.request

def call(path, body=None):
    request = urllib.request.Request(
        os.environ["FEIERABEND_URL"] + path,
        json.dumps(body).encode() if body else None,
        {"Authorization": "Bearer " + os.environ["FEIERABEND_KEY"]})
    return json.load(urllib.request.urlopen(request))

for date in os.environ["FEIERABEND_DAYS"].split(","):
    day = call(f"/days?from={date}&to={date}")[0]
    for total in day["totals"]:
        print(date, total["cost_centre"], total["duration"] / 3600)  # enter it here
    call("/days/sent", [{"date": date, "revision": day["revision"]}])
```
