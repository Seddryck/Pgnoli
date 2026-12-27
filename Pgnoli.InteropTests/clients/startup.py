import sys
import psycopg

port, negotiation = sys.argv[1:]
with psycopg.connect(host="127.0.0.1", port=port, user="fixture", dbname="fixture",
                     sslmode="require", sslnegotiation=negotiation, gssencmode="disable",
                     autocommit=True) as conn:
    assert conn.pgconn.ssl_in_use
    assert conn.execute("select 42").fetchone() == (42,)
