# Export interface

A program on the same computer can read finished days from Feierabend, enter them wherever they are
needed, and report back which days it has sent.

Switch it on under **Settings, Export interface**, and copy the key from there. The address is
`http://127.0.0.1:8767`. It can't be reached from other computers. Every request needs the key:

```
Authorization: Bearer <key>
```

## Read days

`GET /v1/days?from=2027-01-01&to=2027-01-31`

```json
{
  "version": 1,
  "days": [
    {
      "date": "2027-01-11",
      "in": "08:00",
      "out": "17:00",
      "breaks": [{ "from": "12:00", "to": "12:30" }],
      "entries": [
        { "project": "Project A", "costCentre": "1234", "minutes": 180 },
        { "project": "General", "costCentre": null, "minutes": 330 }
      ],
      "revision": "5f0c1a2b3c4d",
      "status": "new"
    }
  ]
}
```

- Only days with a clock-out are included. The day that is still running is not.
- `entries` always add up to the whole day without breaks. They follow the rounding chosen on the
  export page.
- `costCentre` is `null` when the project has none.
- `status` is `new`, `sent`, or `changed` when the hours changed after the day was sent.
- One request can cover up to 400 days.

## Report days as sent

`POST /v1/exports`

```json
{ "days": [{ "date": "2027-01-11", "revision": "5f0c1a2b3c4d" }] }
```

Send the `revision` you got with the day. If the hours changed in the meantime, Feierabend then shows
the day as changed.

## Read projects

`GET /v1/projects` lists all projects with today's cost centre.

## Errors

Errors have a status such as 400 or 401 and say what is wrong: `{ "error": "…" }`.

## Example

A helper in Python that needs no packages:

```python
import json, os, urllib.request

def call(path, body=None):
    request = urllib.request.Request(
        "http://127.0.0.1:8767" + path,
        json.dumps(body).encode() if body else None,
        {"Authorization": "Bearer " + os.environ["FEIERABEND_KEY"]})
    return json.load(urllib.request.urlopen(request))

for day in call("/v1/days?from=2027-01-01&to=2027-01-31")["days"]:
    if day["status"] == "sent":
        continue
    for entry in day["entries"]:
        print(day["date"], entry["costCentre"], entry["minutes"] / 60)  # enter it here
    call("/v1/exports", {"days": [{"date": day["date"], "revision": day["revision"]}]})
```
