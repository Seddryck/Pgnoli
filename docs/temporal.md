# Dates, times and intervals

## Does the value include an offset?

* `date`, `time` and
  `timestamp` carry no time zone. Match the session's
  DateStyle for text. For example, changing from ISO to German changes how a
  date is printed. Binary date fields use a fixed representation.
* `DateTimeOffset` defaults to `timestamptz`.
  Use `FieldDescription.TimeTz("at", EncodingFormat.Binary)` for
  `timetz`. Its handler restores a time and offset
  with 2000-01-01 as a placeholder date. It cannot preserve a calendar date.
  Text requires an explicit offset such as `+05:30`.

## Choose a duration

An explicit `interval` OID or a schema read from
the wire selects `PgInterval(Months, Days, Microseconds)`. For a fixed
duration, declare `With<TimeSpan>` or use `FieldDescription.Interval`.
Both text and binary conversions to `TimeSpan` reject calendar months.
Interval text uses `IntervalStyle=postgres`. Neither interval nor timetz
depends on DateStyle.

## Preserve calendar months in a binary row

Run this as a separate program in a [console project](quickstart.md).

{{sample:imports type-imports binary-fields}}

The first line prints the frame as hex. The UUID starts with `00112233`,
the JSONB field contains `01 7B 7D` (version 1 and `{}`), and the interval
stores -1 microsecond, 1 day and 2 months in that wire order. The second
line prints `2`. Keeping those components separate avoids guessing how
many days a calendar month represents.

[Back to Working with data](types.md#choose-a-family).
