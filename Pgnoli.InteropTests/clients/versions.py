import sys
import psycopg

port, minimum, maximum, expected = sys.argv[1:]
try:
    conn = psycopg.connect(host="127.0.0.1", port=port, user="fixture", dbname="fixture",
                           sslmode="disable", gssencmode="disable", autocommit=True,
                           min_protocol_version=minimum, max_protocol_version=maximum)
except psycopg.OperationalError as error:
    assert expected == "reject" and "Unsupported PostgreSQL protocol version" in str(error), error
else:
    with conn:
        assert expected != "reject"
        assert conn.pgconn.full_protocol_version == 30000 + int(expected[-1])
        if expected == "3.2":
            pg = conn.pgconn
            pg.send_query(b"select wait")
            assert pg.flush() == 0
            conn.cancel_safe(timeout=5)
            result = pg.get_result()
            assert result.error_field(psycopg.pq.DiagnosticField.SQLSTATE) == b"57014"
            assert pg.get_result() is None
        assert conn.execute("select 42").fetchone() == (42,)
