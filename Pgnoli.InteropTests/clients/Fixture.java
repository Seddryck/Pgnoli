import java.math.BigDecimal;
import java.sql.*;
import java.util.Objects;
import org.postgresql.util.PSQLException;

class Fixture {
    static void check(Object actual, Object expected) {
        if (!Objects.equals(actual, expected))
            throw new AssertionError("Expected " + expected + ", got " + actual);
    }

    static void rows(ResultSet result) throws SQLException {
        String[] labels = {"caf\u00e9 \u6771\u4eac", null, ""};
        String[] amounts = {"12.345678", "-0.00001", "3.14159"};
        try (result) {
            for (int i = 0; i < labels.length; i++) {
                check(result.next(), true);
                check(result.getInt(1), i + 1);
                check(result.getString(2), labels[i]);
                check(result.getBigDecimal(3), new BigDecimal(amounts[i]));
            }
            check(result.next(), false);
        }
    }

    static void answer(Statement stmt) throws SQLException {
        try (ResultSet result = stmt.executeQuery("select 42")) {
            check(result.next(), true);
            check(result.getInt(1), 42);
            check(result.next(), false);
        }
    }

    static void expectError(Statement stmt, String sql, String state) throws SQLException {
        try {
            stmt.execute(sql);
            throw new AssertionError("Expected " + state + " for " + sql);
        } catch (PSQLException ex) {
            check(ex.getSQLState(), state);
            check(ex.getServerErrorMessage().getSeverity(), "ERROR");
        }
    }

    public static void main(String[] args) throws SQLException {
        String url = "jdbc:postgresql://127.0.0.1:" + args[0] + "/fixture?user=fixture"
            + "&sslmode=disable&gssEncMode=disable&preferQueryMode=extendedForPrepared&prepareThreshold=1&assumeMinServerVersion=17.6";
        try (Connection conn = DriverManager.getConnection(url);
             Statement stmt = conn.createStatement()) {
            System.out.println("pgJDBC " + conn.getMetaData().getDriverVersion());
            check(conn.getMetaData().getDriverVersion(), "42.7.8");
            check(conn.getMetaData().getDatabaseProductVersion(), "17.6");
            rows(stmt.executeQuery("select * from samples"));
            try (PreparedStatement query = conn.prepareStatement("select * from samples where id >= ?")) {
                query.setInt(1, 1);
                rows(query.executeQuery());
                // Once the driver knows the column OIDs it can request binary formats.
                rows(query.executeQuery());
            }
            try (ResultSet empty = stmt.executeQuery("select * from samples where false")) {
                check(empty.next(), false);
            }
            for (String sql : new String[] {"begin", "commit", "begin", "rollback"})
                check(stmt.execute(sql), false);
            try (PreparedStatement failure = conn.prepareStatement("select 1/?")) {
                failure.setInt(1, 0);
                failure.executeQuery();
                throw new AssertionError("Expected division by zero");
            } catch (PSQLException ex) {
                check(ex.getSQLState(), "22012");
                check(ex.getServerErrorMessage().getSeverity(), "ERROR");
            }
            answer(stmt);
            check(stmt.execute("begin"), false);
            expectError(stmt, "select 1/0", "22012");
            expectError(stmt, "select 42", "25P02");
            check(stmt.execute("rollback"), false);
            answer(stmt);
        }
    }
}
