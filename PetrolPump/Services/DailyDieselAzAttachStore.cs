using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using ZaibPetroleumService.ProjectConnection;

namespace ZaibPetroleumService.Services
{
    /// <summary>
    /// Daily Diesel: customer ↔ AZ Out attach (NK+AZ alag; har attached customer ka apna AZ mix).
    /// Out pe Name=AZ dikhe, entries us customer ke ledger mein save.
    /// </summary>
    internal static class DailyDieselAzAttachStore
    {
        public static void EnsureSchema(SQLiteConnection con)
        {
            if (con == null) return;
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText =
                    @"CREATE TABLE IF NOT EXISTS DailyDieselAzAttach (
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
            return (name ?? "").Trim();
        }

        public static bool IsAttached(string name)
        {
            return !string.IsNullOrEmpty(ResolveAttachedName(name));
        }

        public static string ResolveAttachedName(string name)
        {
            string needle = NormalizeName(name);
            if (needle.Length == 0) return "";
            // NK/AZ khud attach list nahi — unka alag mix
            if (string.Equals(needle, "NK", StringComparison.OrdinalIgnoreCase)
                || string.Equals(needle, "AZ", StringComparison.OrdinalIgnoreCase))
                return "";

            try
            {
                EnsureSchema();
                using (var con = new SQLiteConnection(projectconnection.conReturn()))
                {
                    con.Open();
                    using (var cmd = con.CreateCommand())
                    {
                        cmd.CommandText =
                            @"SELECT Name FROM DailyDieselAzAttach
                              WHERE IFNULL(IsActive,1)=1 AND Name=@n COLLATE NOCASE LIMIT 1";
                        cmd.Parameters.AddWithValue("@n", needle);
                        object o = cmd.ExecuteScalar();
                        if (o != null && o != DBNull.Value)
                            return Convert.ToString(o) ?? needle;
                    }
                }
            }
            catch { }
            return "";
        }

        /// <summary>True agar Daily Diesel pe AZ Out mix chahiye (attach list ya In Parties).</summary>
        public static bool IsAzMixCustomer(string name)
        {
            string n = NormalizeName(name);
            if (n.Length == 0) return false;
            if (IsAttached(n)) return true;
            try { return RateFixPartyStore.IsInParty(n); } catch { return false; }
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
                            @"SELECT Name FROM DailyDieselAzAttach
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

        public static List<string> ListAddCustomerNames()
        {
            var list = new List<string>();
            try
            {
                DataTable dt = MainClass.ExecuteSelectQuery(
                    @"SELECT TRIM(IFNULL(Name,'')) AS Name FROM AddCustomer
                      WHERE TRIM(IFNULL(Name,'')) <> ''
                      ORDER BY Name COLLATE NOCASE",
                    null);
                if (dt == null) return list;
                foreach (DataRow r in dt.Rows)
                {
                    string n = (Convert.ToString(r["Name"]) ?? "").Trim();
                    if (n.Length == 0) continue;
                    if (string.Equals(n, "AZ", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(n);
                }
            }
            catch { }
            return list;
        }

        public static bool Add(string name)
        {
            name = NormalizeName(name);
            if (name.Length == 0) return false;
            if (string.Equals(name, "AZ", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("AZ khud attach nahi hota — kisi customer ke sath Out pe dikhega.");
            if (string.Equals(name, "NK", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("NK+AZ pehle se alag mix hai — yahan attach mat karo.");

            EnsureSchema();
            using (var con = new SQLiteConnection(projectconnection.conReturn()))
            {
                con.Open();
                using (var find = con.CreateCommand())
                {
                    find.CommandText =
                        "SELECT Name, IFNULL(IsActive,1) FROM DailyDieselAzAttach WHERE Name=@n COLLATE NOCASE LIMIT 1";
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
                                        "UPDATE DailyDieselAzAttach SET IsActive=1 WHERE Name=@n COLLATE NOCASE";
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
                    mx.CommandText = "SELECT IFNULL(MAX(SortOrder),0)+1 FROM DailyDieselAzAttach";
                    object o = mx.ExecuteScalar();
                    if (o != null && o != DBNull.Value) nextOrder = Convert.ToInt32(o);
                }
                using (var ins = con.CreateCommand())
                {
                    ins.CommandText =
                        "INSERT INTO DailyDieselAzAttach (Name, IsActive, SortOrder) VALUES (@n, 1, @o)";
                    ins.Parameters.AddWithValue("@n", name);
                    ins.Parameters.AddWithValue("@o", nextOrder);
                    ins.ExecuteNonQuery();
                }
            }
            return true;
        }

        public static void Delete(string name)
        {
            name = NormalizeName(name);
            if (name.Length == 0) return;
            EnsureSchema();
            using (var con = new SQLiteConnection(projectconnection.conReturn()))
            {
                con.Open();
                using (var cmd = con.CreateCommand())
                {
                    cmd.CommandText = "DELETE FROM DailyDieselAzAttach WHERE Name=@n COLLATE NOCASE";
                    cmd.Parameters.AddWithValue("@n", name);
                    cmd.ExecuteNonQuery();
                }
            }
        }
    }
}
