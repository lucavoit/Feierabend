# Export interface

A program on the same computer can read your times from Feierabend. The interface works like the
[Toggl Track API v9](https://engineering.toggl.com/docs/track/), so a program that reads Toggl needs
a new address and a new key.

Switch it on under **Settings, Export interface**, and copy the key from there.

| | Toggl | Feierabend |
| --- | --- | --- |
| Address | `https://api.track.toggl.com/api/v9` | `http://127.0.0.1:8767/api/v9` |
| User name | your API token | the key from the settings |
| Password | `api_token` | `api_token` |

It can't be reached from other computers, and it only reads. Times are changed in the app.

## What is the same as in Toggl

| Request | Answer |
| --- | --- |
| `GET /me` | The user, with `default_workspace_id` |
| `GET /me/time_entries?start_date=…&end_date=…` | A list of time entries, newest first |
| `GET /me/time_entries/current` | The running entry, or `null` |
| `GET /me/projects` | Projects. Add `include_archived=true` for all. |
| `GET /workspaces`, `GET /workspaces/1/projects` | The one workspace, and all projects |

```json
{
  "id": 7399770490,
  "workspace_id": 1,
  "project_id": 2,
  "project_name": "Project A",
  "cost_centre": "1234",
  "description": "",
  "start": "2027-01-11T07:10:00+00:00",
  "stop": "2027-01-11T10:23:00+00:00",
  "duration": 11580,
  "billable": false,
  "tags": []
}
```

- Times are in UTC and `duration` is in seconds. A running entry has no `stop` and a `duration` of -1.
- `start_date` and `end_date` are dates or times such as `2027-01-11T00:00:00Z`. An `end_date` without
  a time is not included, so a whole January is `start_date=2027-01-01&end_date=2027-02-01`.
- Without dates you get the last nine days.
- `since` is not supported.

## What is different

- Entries and projects have a `cost_centre`. It is the one that was valid on that day, or `null`.
- Time without a project is an entry of the project *General*.
- Breaks are not time entries. They are in the days below.

## Finished days, with breaks

`GET /me/days?start_date=2027-01-01&end_date=2027-02-01`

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
    "status": "new"
  }
]
```

- Only days with a clock-out are included.
- `duration` is the time at work without breaks. `time_entries` has the entries of the day as above.
- `totals` has the hours per project, with the rounding chosen on the export page. They add up to the
  whole day.
- `status` is `new`, `sent`, or `changed` when the hours changed after the day was sent.

## Report days as sent

`POST /me/days/sent` with the `revision` you got with each day:

```json
[{ "date": "2027-01-11", "revision": "5f0c1a2b3c4d" }]
```

If the hours changed in the meantime, Feierabend shows the day as changed.

## Errors

As in Toggl, an error has a status such as 400 or 403 and a text that says what is wrong.

## Example

A helper in Python that needs no packages:

```python
import base64, json, os, urllib.request

LOGIN = base64.b64encode((os.environ["FEIERABEND_KEY"] + ":api_token").encode()).decode()

def call(path, body=None):
    request = urllib.request.Request(
        "http://127.0.0.1:8767/api/v9" + path,
        json.dumps(body).encode() if body else None,
        {"Authorization": "Basic " + LOGIN})
    return json.load(urllib.request.urlopen(request))

for day in call("/me/days?start_date=2027-01-01&end_date=2027-02-01"):
    if day["status"] == "sent":
        continue
    for total in day["totals"]:
        print(day["date"], total["cost_centre"], total["duration"] / 3600)  # enter it here
    call("/me/days/sent", [{"date": day["date"], "revision": day["revision"]}])
```
