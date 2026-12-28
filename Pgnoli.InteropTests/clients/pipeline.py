import sys
import psycopg

with psycopg.connect(host="127.0.0.1", port=int(sys.argv[1]), user="fixture",
                     dbname="fixture", sslmode="disable", gssencmode="disable",
                     prepare_threshold=None, autocommit=True) as conn:
    with conn.pipeline() as pipeline:
        results = [conn.execute(sql) for sql in ("select 42", "select 43", "select 42")]
        pipeline.sync()
        assert [cursor.fetchone() for cursor in results] == [(42,), (43,), (42,)]

        first = conn.execute("select 42")
        conn.execute("select 1/0")
        conn.execute("select 42")
        try:
            pipeline.sync()
        except psycopg.errors.DivisionByZero as error:
            assert error.sqlstate == "22012"
        else:
            raise AssertionError("Expected division by zero")
        assert first.fetchone() == (42,)
        retry = conn.execute("select 43")
    assert retry.fetchone() == (43,)
