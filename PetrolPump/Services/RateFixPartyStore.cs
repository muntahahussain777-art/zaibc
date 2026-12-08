using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Text;
using ZaibPetroleumService.ProjectConnection;

namespace ZaibPetroleumService.Services
{
    /// <summary>
    /// Rate Fix In-party names — form se add; in list = Daily Diesel pe AZ nahi.
    /// Roznamcha Name bilkul isi spelling se match hona chahiye.
    /// </summary>
    internal static class RateFixPartyStore
    {
        public static void EnsureSchema(SQLiteConnection con)
        {
            if (con == null) return;
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText =
                    @"CREATE TABLE IF NOT EXISTS RateFixInParty (
                        Name TEXT PRIMARY KEY COLLATE NOCASE,
                        IsActive INTEGER NOT NULL DEFAULT 1,
                        SortOrder INTEGER NOT NULL DEFAULT 0
                      )";
                cmd.ExecuteNonQuery();
            }
        }

        public static void EnsureSchema()
        {
            using (var con = new SQLiteConnection(projectconnection.conReturn()))
            {
                con.Open();
                EnsureSchema(con);
            }
        }

        public static string NormalizeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "";
            var sb = new StringBuilder();
            bool space = false;
            foreach (char c in name.Trim())
            {
                if (char.IsWhiteSpace(c))
                {
                    space = true;
                    continue;
                }
                if (space && sb.Length > 0) sb.Append(' ');
                space = false;
                sb.Append(char.ToUpperInvariant(c));
            }
            return sb.ToString();
        }

        public static List<string> ListActiveNames()
        {
            EnsureSchema();
            var list = new List<string>();
            try
            {
                using (var con = new SQLiteConnection(projectconnection.conReturn()))
                {
                    con.Open();
                    using (var cmd = con.CreateCommand())
                    {
                        cmd.CommandText =
                            @"SELECT Name FROM RateFixInParty
                              WHERE IFNULL(IsActive,1)=1
                              ORDER BY SortOrder, Name COLLATE NOCASE";
                        using (var r = cmd.ExecuteReader())
                        {
                            while (r.Read())
                            {
                                string n = (Convert.ToString(r[0]) ?? "").Trim();
                                if (n.Length > 0) list.Add(n);
                            }
                        }
                    }
                }
            }
            catch { }
            return list;
        }

        /// <summary>
        /// True agar Roznamcha party active In Parties list mein hai.
        /// Match: exact (case/space normalize) — spelling alag ho to match nahi (Khadim ≠ KADAM).
        /// </summary>
        public static bool IsInParty(string name)
        {
            return !string.IsNullOrEmpty(ResolveInPartyName(name));
        }

        /// <summary>Matched In Party display name, ya empty.</summary>
        public static string ResolveInPartyName(string name)
        {
            string needle = NormalizeName(name);
            if (needle.Length == 0) return "";
            try
            {
                EnsureSchema();
                using (var con = new SQLiteConnection(projectconnection.conReturn()))
                {
                    con.Open();
                    using (var cmd = con.CreateCommand())
                    {
                        cmd.CommandText =
                            @"SELECT Name FROM RateFixInParty WHERE IFNULL(IsActive,1)=1";
                        using (var r = cmd.ExecuteReader())
                        {
                            while (r.Read())
                            {
                                string n = (Convert.ToString(r[0]) ?? "").Trim();
                                if (NormalizeName(n) == needle)
                                    return n;
                            }
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        public static DataTable LoadAll()
        {
            EnsureSchema();
            DataTable dt = MainClass.ExecuteSelectQuery(
                @"SELECT Name, IFNULL(IsActive,1) AS IsActive, IFNULL(SortOrder,0) AS SortOrder
                  FROM RateFixInParty
                  ORDER BY SortOrder, Name COLLATE NOCASE",
                null);
            return dt ?? new DataTable();
        }

        public static bool AddParty(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return false;
            EnsureSchema();
            using (var con = new SQLiteConnection(projectconnection.conReturn()))
            {
                con.Open();
                using (var find = con.CreateCommand())
                {
                    find.CommandText =
                        "SELECT Name, IFNULL(IsActive,1) FROM RateFixInParty WHERE Name=@n COLLATE NOCASE LIMIT 1";
                    find.Parameters.AddWithValue("@n", name);
                    using (var r = find.ExecuteReader())
                    {
                        if (r.Read())
                        {
                            string existing = Convert.ToString(r[0]) ?? name;
                            int active = Convert.ToInt32(r[1]);
                            r.Close();
                            if (active == 0)
                            {
                                using (var react = con.CreateCommand())
                                {
                                    react.CommandText =
                                        "UPDATE RateFixInParty SET IsActive=1 WHERE Name=@n COLLATE NOCASE";
                                    react.Parameters.AddWithValue("@n", existing);
                                    react.ExecuteNonQuery();
                                }
                            }
                            return true;
                        }
                    }
                }
                int nextOrder = 0;
                using (var mx = con.CreateCommand())
                {
                    mx.CommandText = "SELECT IFNULL(MAX(SortOrder),0)+1 FROM RateFixInParty";
                    object o = mx.ExecuteScalar();
                    if (o != null && o != DBNull.Value) nextOrder = Convert.ToInt32(o);
                }
                using (var ins = con.CreateCommand())
                {
                    ins.CommandText =
                        "INSERT INTO RateFixInParty (Name, IsActive, SortOrder) VALUES (@n, 1, @o)";
                    ins.Parameters.AddWithValue("@n", name);
                    ins.Parameters.AddWithValue("@o", nextOrder);
                    ins.ExecuteNonQuery();
                }
            }
            return true;
        }

        public static void Deactivate(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return;
            EnsureSchema();
            using (var con = new SQLiteConnection(projectconnection.conReturn()))
            {
                con.Open();
                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText =
                        "UPDATE RateFixInParty SET IsActive=0 WHERE Name=@n COLLATE NOCASE";
                    cmd.Parameters.AddWithValue("@n", name);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public static void Delete(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return;
            EnsureSchema();
            using (var con = new SQLiteConnection(projectconnection.conReturn()))
            {
                con.Open();
                using (var tx = con.BeginTransaction())
                {
                    using (var d1 = con.CreateCommand())
                    {
                        d1.Transaction = tx;
                        d1.CommandText =
                            "DELETE FROM RateFixPartyRate WHERE PartyName=@n COLLATE NOCASE";
                        d1.Parameters.AddWithValue("@n", name);
                        try { d1.ExecuteNonQuery(); } catch { }
                    }
                    using (var d2 = con.CreateCommand())
                    {
                        d2.Transaction = tx;
                        d2.CommandText =
                            "DELETE FROM RateFixInParty WHERE Name=@n COLLATE NOCASE";
                        d2.Parameters.AddWithValue("@n", name);
                        d2.ExecuteNonQuery();
                    }
                    tx.Commit();
                }
            }
        }

        /// <summary>Roznamcha Add2 names — In Parties pick list ke liye.</summary>
        public static List<string> ListStockPartyNames()
        {
            var list = new List<string>();
            try
            {
                DataTable dt = MainClass.ExecuteSelectQuery(
                    @"SELECT TRIM(IFNULL(PartyName,'')) AS PartyName
                      FROM StockPartyName
                      WHERE TRIM(IFNULL(PartyName,'')) <> ''
                      ORDER BY PartyName COLLATE NOCASE",
                    null);
                if (dt == null) return list;
                foreach (DataRow r in dt.Rows)
                {
                    string n = (Convert.ToString(r["PartyName"]) ?? "").Trim();
                    if (n.Length > 0) list.Add(n);
                }
            }
            catch { }
            return list;
        }
    }
}
