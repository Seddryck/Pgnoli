import sys
from decimal import Decimal

import psycopg
from psycopg.types.numeric import Int4

print("Psycopg", psycopg.__version__, "libpq", psycopg.pq.version())
assert psycopg.__version__ == "3.2.10"
rows = [
    (1, "café 東京", Decimal("12.345678")),
    (2, None, Decimal("-0.00001")),
    (3, "", Decimal("3.14159")),
]


def expect_error(conn, sqlstate, sql, params=None):
    try:
        conn.execute(sql, params)
    except psycopg.Error as error:
        assert error.sqlstate == sqlstate
        assert error.diag.severity == "ERROR"
    else:
        raise AssertionError(f"Expected {sqlstate} for {sql}")


with psycopg.connect(host="127.0.0.1", port=int(sys.argv[1]), user="fixture",
                     dbname="fixture", sslmode="disable", gssencmode="disable",
                     autocommit=True) as conn:
    assert conn.info.server_version == 170006
    assert conn.execute("select * from samples").fetchall() == rows
    assert conn.execute("select * from samples where id >= %s",
                        (Int4(1),), binary=True).fetchall() == rows
    assert conn.execute("select * from samples where false").fetchall() == []
    for sql in ("begin", "commit", "begin", "rollback"):
        assert conn.execute(sql).statusmessage == sql.upper()
        assert conn.info.transaction_status.name == ("INTRANS" if sql == "begin" else "IDLE")
    expect_error(conn, "22012", "select 1/%s", (Int4(0),))
    assert conn.info.transaction_status.name == "IDLE"
    assert conn.execute("select 42").fetchall() == [(42,)]

    conn.execute("begin")
    expect_error(conn, "22012", "select 1/%s", (Int4(0),))
    assert conn.info.transaction_status.name == "INERROR"
    expect_error(conn, "25P02", "select 42")
    assert conn.info.transaction_status.name == "INERROR"
    assert conn.execute("commit").statusmessage == "ROLLBACK"
    assert conn.info.transaction_status.name == "IDLE"
    assert conn.execute("select 42").fetchall() == [(42,)]
