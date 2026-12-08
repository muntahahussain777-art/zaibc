using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using ZaibPetroleumService.ProjectConnection;

namespace ZaibPetroleumService.Services
{
    /// <summary>
    /// Other customers — Cruiser / Single / Das Wheeler pe alag Daily Diesel rate (Rate Fix).
    /// </summary>
    internal static class CustomerVehicleRateStore
    {
        public static void EnsureSchema(SQLiteConnection con)
        {
            if (con == null) return;
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText =
                    @"CREATE TABLE IF NOT EXISTS CustomerVehicleRates (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        CustomerName TEXT NOT NULL COLLATE NOCASE,
                        VehicleModel TEXT NOT NULL COLLATE NOCASE,
                        DailyDieselRate REAL NOT NULL DEFAULT 0,
                        UNIQUE(CustomerName, VehicleModel)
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

        /// <summary>Roznamcha party names — NK / -Nk exclude (unki rate VehicleTypeRates pe).</summary>
        public static List<string> ListOtherCustomers()
        {
            EnsureSchema();
            var list = new List<string>();
            try
            {
                DataTable dt = MainClass.ExecuteSelectQuery(
                    @"SELECT PartyName FROM StockPartyName
                      WHERE TRIM(IFNULL(PartyName,'')) <> ''
                      ORDER BY PartyName COLLATE NOCASE
                      LIMIT 500",
                    null);
                if (dt == null) return list;
                foreach (DataRow row in dt.Rows)
                {
                    string n = (row["PartyName"]?.ToString() ?? "").Trim();
                    if (n.Length == 0) continue;
                    if (RoznamchaLedgerPoster.IsNkPartyName(n)) continue;
                    list.Add(n);
                }
            }
            catch { }
            return list;
        }

        public static decimal GetRate(string customerName, string vehicleModel)
        {
            string cust = (customerName ?? "").Trim();
            string model = VehicleTypeRateStore.NormalizeModel(vehicleModel);
            if (cust.Length == 0) return 0;
            try
            {
                EnsureSchema();
                DataTable dt = MainClass.ExecuteSelectQuery(
                    @"SELECT DailyDieselRate FROM CustomerVehicleRates
                      WHERE TRIM(IFNULL(CustomerName,'')) = @c COLLATE NOCASE
                        AND TRIM(IFNULL(VehicleModel,'')) = @m COLLATE NOCASE
                      LIMIT 1",
                    new Hashtable { { "@c", cust }, { "@m", model } });
                if (dt != null && dt.Rows.Count > 0 && dt.Rows[0]["DailyDieselRate"] != DBNull.Value)
                    return Convert.ToDecimal(dt.Rows[0]["DailyDieselRate"]);
            }
            catch { }
            return 0;
        }

        public static DataTable LoadAll()
        {
            EnsureSchema();
            DataTable dt = MainClass.ExecuteSelectQuery(
                @"SELECT CustomerName, VehicleModel, DailyDieselRate
                  FROM CustomerVehicleRates
                  ORDER BY CustomerName COLLATE NOCASE, VehicleModel COLLATE NOCASE",
                null);
            return dt ?? new DataTable();
        }

        public static void SaveAll(IEnumerable<(string customer, string model, decimal rate)> rows)
        {
            EnsureSchema();
            using (var con = new SQLiteConnection(projectconnection.conReturn()))
            {
                con.Open();
                using (var tx = con.BeginTransaction())
                {
                    foreach (var row in rows)
                    {
                        string cust = (row.customer ?? "").Trim();
                        string model = VehicleTypeRateStore.NormalizeModel(row.model);
                        if (cust.Length == 0) continue;

                        using (var upd = con.CreateCommand())
                        {
                            upd.Transaction = tx;
                            upd.CommandText =
                                @"UPDATE CustomerVehicleRates SET DailyDieselRate=@r
                                  WHERE TRIM(IFNULL(CustomerName,'')) = @c COLLATE NOCASE
                                    AND TRIM(IFNULL(VehicleModel,'')) = @m COLLATE NOCASE";
                            upd.Parameters.AddWithValue("@c", cust);
                            upd.Parameters.AddWithValue("@m", model);
                            upd.Parameters.AddWithValue("@r", (double)row.rate);
                            if (upd.ExecuteNonQuery() > 0) continue;
                        }

                        using (var ins = con.CreateCommand())
                        {
                            ins.Transaction = tx;
                            ins.CommandText =
                                @"INSERT INTO CustomerVehicleRates (CustomerName, VehicleModel, DailyDieselRate)
                                  VALUES (@c, @m, @r)";
                            ins.Parameters.AddWithValue("@c", cust);
                            ins.Parameters.AddWithValue("@m", model);
                            ins.Parameters.AddWithValue("@r", (double)row.rate);
                            ins.ExecuteNonQuery();
                        }
                    }
                    tx.Commit();
                }
            }
        }
    }
}
