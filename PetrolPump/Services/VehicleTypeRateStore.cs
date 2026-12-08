using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using ZaibPetroleumService.ProjectConnection;

namespace ZaibPetroleumService.Services
{
    /// <summary>
    /// Rate Fix: Location (Band Murad|Bazar) × Item (Diesel|Chaliyan) × Vehicle × InParty + AZ + Dealer.
    /// </summary>
    internal static class VehicleTypeRateStore
    {
        public static readonly string[] DefaultModels = { "Single", "Cruiser", "Das Wheeler" };
        public static readonly string[] Locations = { "Band Murad", "Bazar" };
        public static readonly string[] Items = { "Diesel", "Chaliyan" };

        /// <summary>Legacy static Models — same as ListVehicleModels() for callers that expect array.</summary>
        public static string[] Models
        {
            get
            {
                var list = ListVehicleModels();
                return list.Count > 0 ? list.ToArray() : (string[])DefaultModels.Clone();
            }
        }

        public static void EnsureSchema(SQLiteConnection con)
        {
            if (con == null) return;

            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText =
                    @"CREATE TABLE IF NOT EXISTS RateFixVehicleModel (
                        Name TEXT PRIMARY KEY COLLATE NOCASE
                      )";
                cmd.ExecuteNonQuery();
            }
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText =
                    @"CREATE TABLE IF NOT EXISTS RateFixCell (
                        Location TEXT NOT NULL,
                        Item TEXT NOT NULL,
                        VehicleModel TEXT NOT NULL,
                        AzRate REAL NOT NULL DEFAULT 0,
                        DealerRate REAL NOT NULL DEFAULT 0,
                        OtherCustomerRate REAL NOT NULL DEFAULT 0,
                        PRIMARY KEY (Location, Item, VehicleModel)
                      )";
                cmd.ExecuteNonQuery();
            }
            EnsureColumn(con, "RateFixCell", "OtherCustomerRate", "REAL NOT NULL DEFAULT 0");
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText =
                    @"CREATE TABLE IF NOT EXISTS RateFixPartyRate (
                        Location TEXT NOT NULL,
                        Item TEXT NOT NULL,
                        VehicleModel TEXT NOT NULL,
                        PartyName TEXT NOT NULL COLLATE NOCASE,
                        InRate REAL NOT NULL DEFAULT 0,
                        PRIMARY KEY (Location, Item, VehicleModel, PartyName)
                      )";
                cmd.ExecuteNonQuery();
            }

            RateFixPartyStore.EnsureSchema(con);

            // Keep legacy table for migration / old code paths
            EnsureLegacyVehicleTypeRates(con);
            MigrateCursorToCruiser(con);
            SeedDefaultModels(con);
            MigrateLegacyIntoRateFix(con);
            EnsureCellsForAllModels(con);
        }

        private static void EnsureLegacyVehicleTypeRates(SQLiteConnection con)
        {
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText =
                    @"CREATE TABLE IF NOT EXISTS VehicleTypeRates (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        VehicleModel TEXT NOT NULL COLLATE NOCASE,
                        DailyDieselRate REAL NOT NULL DEFAULT 0,
                        NkDailyDieselRate REAL NOT NULL DEFAULT 0,
                        AzDailyDieselRate REAL NOT NULL DEFAULT 0,
                        DealerAmountRate REAL NOT NULL DEFAULT 0,
                        UNIQUE(VehicleModel)
                      )";
                cmd.ExecuteNonQuery();
            }
            EnsureColumn(con, "VehicleTypeRates", "NkDailyDieselRate", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(con, "VehicleTypeRates", "AzDailyDieselRate", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(con, "VehicleTypeRates", "DealerAmountRate", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(con, "VehicleTypeRates", "DailyDieselRate", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(con, "VehicleTypeRates", "CustomerRate", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(con, "VehicleTypeRates", "BandMuradCustomerRate", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(con, "VehicleTypeRates", "BazarCustomerRate", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(con, "VehicleTypeRates", "BazarNkDailyDieselRate", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(con, "VehicleTypeRates", "BazarAzDailyDieselRate", "REAL NOT NULL DEFAULT 0");
            EnsureColumn(con, "VehicleTypeRates", "BazarDealerAmountRate", "REAL NOT NULL DEFAULT 0");
        }

        private static void SeedDefaultModels(SQLiteConnection con)
        {
            foreach (string model in DefaultModels)
            {
                using (var find = con.CreateCommand())
                {
                    find.CommandText =
                        "SELECT 1 FROM RateFixVehicleModel WHERE Name=@m COLLATE NOCASE LIMIT 1";
                    find.Parameters.AddWithValue("@m", model);
                    if (find.ExecuteScalar() != null) continue;
                }
                using (var ins = con.CreateCommand())
                {
                    ins.CommandText = "INSERT INTO RateFixVehicleModel (Name) VALUES (@m)";
                    ins.Parameters.AddWithValue("@m", model);
                    ins.ExecuteNonQuery();
                }
            }
        }

        private static void EnsureCellsForAllModels(SQLiteConnection con)
        {
            var models = new List<string>();
            using (var q = con.CreateCommand())
            {
                q.CommandText = "SELECT Name FROM RateFixVehicleModel ORDER BY Name COLLATE NOCASE";
                using (var r = q.ExecuteReader())
                {
                    while (r.Read())
                    {
                        string n = (Convert.ToString(r[0]) ?? "").Trim();
                        if (n.Length > 0) models.Add(n);
                    }
                }
            }
            if (models.Count == 0)
            {
                foreach (string m in DefaultModels) models.Add(m);
            }

            foreach (string loc in Locations)
            {
                foreach (string item in Items)
                {
                    foreach (string model in models)
                    {
                        using (var find = con.CreateCommand())
                        {
                            find.CommandText =
                                @"SELECT 1 FROM RateFixCell
                                  WHERE Location=@l COLLATE NOCASE AND Item=@i COLLATE NOCASE
                                    AND VehicleModel=@m COLLATE NOCASE LIMIT 1";
                            find.Parameters.AddWithValue("@l", loc);
                            find.Parameters.AddWithValue("@i", item);
                            find.Parameters.AddWithValue("@m", model);
                            if (find.ExecuteScalar() != null) continue;
                        }
                        using (var ins = con.CreateCommand())
                        {
                            ins.CommandText =
                                @"INSERT INTO RateFixCell (Location, Item, VehicleModel, AzRate, DealerRate, OtherCustomerRate)
                                  VALUES (@l, @i, @m, 0, 0, 0)";
                            ins.Parameters.AddWithValue("@l", loc);
                            ins.Parameters.AddWithValue("@i", item);
                            ins.Parameters.AddWithValue("@m", model);
                            ins.ExecuteNonQuery();
                        }
                    }
                }
            }
        }

        private static bool _legacyMigrated;

        private static void MigrateLegacyIntoRateFix(SQLiteConnection con)
        {
            if (_legacyMigrated) return;
            try
            {
                // Only migrate once: if any RateFixCell already has non-zero rates, skip bulk migrate
                using (var chk = con.CreateCommand())
                {
                    chk.CommandText =
                        "SELECT COUNT(1) FROM RateFixCell WHERE IFNULL(AzRate,0)<>0 OR IFNULL(DealerRate,0)<>0";
                    object o = chk.ExecuteScalar();
                    long n = (o == null || o == DBNull.Value) ? 0 : Convert.ToInt64(o);
                    if (n > 0) { _legacyMigrated = true; return; }
                }

                using (var q = con.CreateCommand())
                {
                    q.CommandText =
                        @"SELECT VehicleModel,
                                 IFNULL(NkDailyDieselRate,0), IFNULL(AzDailyDieselRate,0),
                                 IFNULL(DealerAmountRate,0), IFNULL(DailyDieselRate,0),
                                 IFNULL(CustomerRate,0), IFNULL(BandMuradCustomerRate,0),
                                 IFNULL(BazarNkDailyDieselRate,0), IFNULL(BazarAzDailyDieselRate,0),
                                 IFNULL(BazarDealerAmountRate,0), IFNULL(BazarCustomerRate,0)
                          FROM VehicleTypeRates";
                    using (var r = q.ExecuteReader())
                    {
                        var rows = new List<object[]>();
                        while (r.Read())
                        {
                            var arr = new object[11];
                            for (int i = 0; i < 11; i++) arr[i] = r.IsDBNull(i) ? 0 : r.GetValue(i);
                            rows.Add(arr);
                        }
                        r.Close();

                        foreach (var arr in rows)
                        {
                            string model = NormalizeModel(Convert.ToString(arr[0]));
                            decimal nk = ToDec(arr[1]);
                            decimal az = ToDec(arr[2]);
                            decimal dealer = ToDec(arr[3]);
                            decimal legacy = ToDec(arr[4]);
                            decimal cust = ToDec(arr[5]);
                            if (cust <= 0) cust = ToDec(arr[6]);
                            if (nk <= 0 && legacy > 0) nk = legacy;
                            if (az <= 0 && legacy > 0) az = legacy;
                            decimal bNk = ToDec(arr[7]);
                            decimal bAz = ToDec(arr[8]);
                            decimal bDealer = ToDec(arr[9]);
                            decimal bCust = ToDec(arr[10]);

                            // Old rates were Diesel-only; map to Band Murad Diesel + Bazar Diesel
                            UpsertCell(con, null, "Band Murad", "Diesel", model, az, dealer, cust);
                            UpsertCell(con, null, "Bazar", "Diesel", model, bAz, bDealer, bCust);

                            // Party rates: map old NK → party "NK" if exists later; Customer → "Inayat" seed
                            UpsertPartyRate(con, null, "Band Murad", "Diesel", model, "Inayat", cust > 0 ? cust : nk);
                            UpsertPartyRate(con, null, "Bazar", "Diesel", model, "Inayat", bCust > 0 ? bCust : bNk);
                            if (nk > 0)
                                UpsertPartyRate(con, null, "Band Murad", "Diesel", model, "NK", nk);
                            if (bNk > 0)
                                UpsertPartyRate(con, null, "Bazar", "Diesel", model, "NK", bNk);
                        }
                    }
                }
            }
            catch { }
            _legacyMigrated = true;
        }

        private static decimal ToDec(object o)
        {
            if (o == null || o == DBNull.Value) return 0;
            try { return Convert.ToDecimal(o); } catch { return 0; }
        }

        private static void MigrateCursorToCruiser(SQLiteConnection con)
        {
            try
            {
                using (var ren = con.CreateCommand())
                {
                    ren.CommandText =
                        "UPDATE RateFixVehicleModel SET Name='Cruiser' WHERE Name='Cursor' COLLATE NOCASE";
                    try { ren.ExecuteNonQuery(); } catch { }
                }
                using (var ren2 = con.CreateCommand())
                {
                    ren2.CommandText =
                        "UPDATE VehicleTypeRates SET VehicleModel='Cruiser' WHERE TRIM(IFNULL(VehicleModel,''))='Cursor' COLLATE NOCASE";
                    try { ren2.ExecuteNonQuery(); } catch { }
                }
            }
            catch { }
        }

        private static void EnsureColumn(SQLiteConnection con, string table, string column, string type)
        {
            using (var info = con.CreateCommand())
            {
                info.CommandText = $"PRAGMA table_info({table})";
                using (var r = info.ExecuteReader())
                {
                    while (r.Read())
                    {
                        if (string.Equals(Convert.ToString(r["name"]), column, StringComparison.OrdinalIgnoreCase))
                            return;
                    }
                }
            }
            using (var alter = con.CreateCommand())
            {
                alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {type}";
                alter.ExecuteNonQuery();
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

        public static bool IsBazarLocation(string location)
        {
            return (location ?? "").IndexOf("Bazar", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string NormalizeLocation(string location)
        {
            return IsBazarLocation(location) ? "Bazar" : "Band Murad";
        }

        public static string NormalizeItem(string item)
        {
            string s = (item ?? "").Trim();
            if (s.IndexOf("Chaliyan", StringComparison.OrdinalIgnoreCase) >= 0
                || s.IndexOf("Chalian", StringComparison.OrdinalIgnoreCase) >= 0)
                return "Chaliyan";
            return "Diesel";
        }

        public static string NormalizeModel(string vehicleModel)
        {
            string m = (vehicleModel ?? "").Trim();
            if (m.Length == 0) return "Single";
            if (string.Equals(m, "Cruiser", StringComparison.OrdinalIgnoreCase)
                || string.Equals(m, "Cursor", StringComparison.OrdinalIgnoreCase))
                return "Cruiser";
            if (string.Equals(m, "Das Wheeler", StringComparison.OrdinalIgnoreCase)
                || string.Equals(m, "DasWheeler", StringComparison.OrdinalIgnoreCase)
                || string.Equals(m, "10 Wheeler", StringComparison.OrdinalIgnoreCase))
                return "Das Wheeler";
            if (string.Equals(m, "Single", StringComparison.OrdinalIgnoreCase))
                return "Single";

            // Match any known RateFix vehicle
            try
            {
                foreach (string known in ListVehicleModels())
                {
                    if (string.Equals(known, m, StringComparison.OrdinalIgnoreCase))
                        return known;
                }
            }
            catch { }
            return m; // keep custom model name as-is
        }

        public static List<string> ListVehicleModels()
        {
            var list = new List<string>();
            try
            {
                EnsureSchema();
                DataTable dt = MainClass.ExecuteSelectQuery(
                    "SELECT Name FROM RateFixVehicleModel ORDER BY Name COLLATE NOCASE", null);
                if (dt != null)
                {
                    foreach (DataRow r in dt.Rows)
                    {
                        string n = (Convert.ToString(r["Name"]) ?? "").Trim();
                        if (n.Length > 0) list.Add(n);
                    }
                }
            }
            catch { }
            if (list.Count == 0)
            {
                foreach (string m in DefaultModels) list.Add(m);
            }
            return list;
        }

        public static bool AddVehicleModel(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return false;
            name = NormalizeModel(name);
            EnsureSchema();
            using (var con = new SQLiteConnection(projectconnection.conReturn()))
            {
                con.Open();
                using (var find = con.CreateCommand())
                {
                    find.CommandText =
                        "SELECT 1 FROM RateFixVehicleModel WHERE Name=@m COLLATE NOCASE LIMIT 1";
                    find.Parameters.AddWithValue("@m", name);
                    if (find.ExecuteScalar() != null) return true;
                }
                using (var ins = con.CreateCommand())
                {
                    ins.CommandText = "INSERT INTO RateFixVehicleModel (Name) VALUES (@m)";
                    ins.Parameters.AddWithValue("@m", name);
                    ins.ExecuteNonQuery();
                }
                EnsureCellsForAllModels(con);
            }
            return true;
        }

        /// <summary>
        /// Lookup: party InRate + OtherCustomer + Az + Dealer for Location×Item×Model.
        /// </summary>
        public static (decimal inRate, decimal otherCustomer, decimal az, decimal dealer) GetRates(
            string location, string item, string vehicleModel, string partyName)
        {
            string loc = NormalizeLocation(location);
            string it = NormalizeItem(item);
            string model = NormalizeModel(vehicleModel);
            string party = (partyName ?? "").Trim();
            decimal inRate = 0, other = 0, az = 0, dealer = 0;
            try
            {
                EnsureSchema();
                DataTable cell = MainClass.ExecuteSelectQuery(
                    @"SELECT IFNULL(AzRate,0) AS AzRate, IFNULL(DealerRate,0) AS DealerRate,
                             IFNULL(OtherCustomerRate,0) AS OtherCustomerRate
                      FROM RateFixCell
                      WHERE Location=@l COLLATE NOCASE AND Item=@i COLLATE NOCASE
                        AND VehicleModel=@m COLLATE NOCASE LIMIT 1",
                    new System.Collections.Hashtable
                    {
                        { "@l", loc }, { "@i", it }, { "@m", model }
                    });
                if (cell != null && cell.Rows.Count > 0)
                {
                    az = Convert.ToDecimal(cell.Rows[0]["AzRate"]);
                    dealer = Convert.ToDecimal(cell.Rows[0]["DealerRate"]);
                    other = Convert.ToDecimal(cell.Rows[0]["OtherCustomerRate"]);
                }

                if (party.Length > 0)
                {
                    DataTable pr = MainClass.ExecuteSelectQuery(
                        @"SELECT IFNULL(InRate,0) AS InRate FROM RateFixPartyRate
                          WHERE Location=@l COLLATE NOCASE AND Item=@i COLLATE NOCASE
                            AND VehicleModel=@m COLLATE NOCASE
                            AND PartyName=@p COLLATE NOCASE LIMIT 1",
                        new System.Collections.Hashtable
                        {
                            { "@l", loc }, { "@i", it }, { "@m", model }, { "@p", party }
                        });
                    if (pr != null && pr.Rows.Count > 0)
                        inRate = Convert.ToDecimal(pr.Rows[0]["InRate"]);
                }
            }
            catch { }
            return (inRate, other, az, dealer);
        }

        /// <summary>Legacy API — maps to Band Murad/Bazar Diesel only (no item/party).</summary>
        public static (decimal nk, decimal az, decimal dealer, decimal customer) GetRatesForLocation(
            string vehicleModel, string location)
        {
            var r = GetRates(location, "Diesel", vehicleModel, "Inayat");
            var nk = GetRates(location, "Diesel", vehicleModel, "NK");
            return (nk.inRate, r.az, r.dealer, r.otherCustomer > 0 ? r.otherCustomer : r.inRate);
        }

        public static DataTable LoadCells()
        {
            EnsureSchema();
            DataTable dt = MainClass.ExecuteSelectQuery(
                @"SELECT Location, Item, VehicleModel,
                         IFNULL(AzRate,0) AS AzRate, IFNULL(DealerRate,0) AS DealerRate,
                         IFNULL(OtherCustomerRate,0) AS OtherCustomerRate
                  FROM RateFixCell
                  ORDER BY Location, Item, VehicleModel",
                null);
            return dt ?? new DataTable();
        }

        public static DataTable LoadPartyRates(string partyName)
        {
            EnsureSchema();
            partyName = (partyName ?? "").Trim();
            DataTable dt = MainClass.ExecuteSelectQuery(
                @"SELECT Location, Item, VehicleModel, PartyName, IFNULL(InRate,0) AS InRate
                  FROM RateFixPartyRate
                  WHERE PartyName=@p COLLATE NOCASE
                  ORDER BY Location, Item, VehicleModel",
                new System.Collections.Hashtable { { "@p", partyName } });
            return dt ?? new DataTable();
        }

        public static void SaveBlockRates(
            string partyName,
            IEnumerable<(string location, string item, string model, decimal inRate, decimal otherCustomer, decimal az, decimal dealer)> rows)
        {
            partyName = (partyName ?? "").Trim();
            // party optional for Other/AZ/Dealer — but In Party rates need a name
            EnsureSchema();
            if (partyName.Length > 0)
                RateFixPartyStore.AddParty(partyName);

            using (var con = new SQLiteConnection(projectconnection.conReturn()))
            {
                con.Open();
                using (var tx = con.BeginTransaction())
                {
                    foreach (var row in rows)
                    {
                        string loc = NormalizeLocation(row.location);
                        string it = NormalizeItem(row.item);
                        string model = NormalizeModel(row.model);
                        decimal inR = row.inRate < 0 ? 0 : row.inRate;
                        decimal other = row.otherCustomer < 0 ? 0 : row.otherCustomer;
                        decimal az = row.az < 0 ? 0 : row.az;
                        decimal dealer = row.dealer < 0 ? 0 : row.dealer;

                        UpsertCell(con, tx, loc, it, model, az, dealer, other);
                        if (partyName.Length > 0)
                            UpsertPartyRate(con, tx, loc, it, model, partyName, inR);
                    }
                    tx.Commit();
                }
            }
        }

        private static void UpsertCell(
            SQLiteConnection con, SQLiteTransaction tx,
            string loc, string item, string model, decimal az, decimal dealer, decimal otherCustomer = 0)
        {
            using (var upd = con.CreateCommand())
            {
                upd.Transaction = tx;
                upd.CommandText =
                    @"UPDATE RateFixCell SET AzRate=@az, DealerRate=@d, OtherCustomerRate=@o
                      WHERE Location=@l COLLATE NOCASE AND Item=@i COLLATE NOCASE
                        AND VehicleModel=@m COLLATE NOCASE";
                upd.Parameters.AddWithValue("@l", loc);
                upd.Parameters.AddWithValue("@i", item);
                upd.Parameters.AddWithValue("@m", model);
                upd.Parameters.AddWithValue("@az", (double)az);
                upd.Parameters.AddWithValue("@d", (double)dealer);
                upd.Parameters.AddWithValue("@o", (double)otherCustomer);
                if (upd.ExecuteNonQuery() > 0) return;
            }
            using (var ins = con.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText =
                    @"INSERT INTO RateFixCell (Location, Item, VehicleModel, AzRate, DealerRate, OtherCustomerRate)
                      VALUES (@l, @i, @m, @az, @d, @o)";
                ins.Parameters.AddWithValue("@l", loc);
                ins.Parameters.AddWithValue("@i", item);
                ins.Parameters.AddWithValue("@m", model);
                ins.Parameters.AddWithValue("@az", (double)az);
                ins.Parameters.AddWithValue("@d", (double)dealer);
                ins.Parameters.AddWithValue("@o", (double)otherCustomer);
                ins.ExecuteNonQuery();
            }
        }

        private static void UpsertPartyRate(
            SQLiteConnection con, SQLiteTransaction tx,
            string loc, string item, string model, string party, decimal inRate)
        {
            using (var upd = con.CreateCommand())
            {
                upd.Transaction = tx;
                upd.CommandText =
                    @"UPDATE RateFixPartyRate SET InRate=@r
                      WHERE Location=@l COLLATE NOCASE AND Item=@i COLLATE NOCASE
                        AND VehicleModel=@m COLLATE NOCASE AND PartyName=@p COLLATE NOCASE";
                upd.Parameters.AddWithValue("@l", loc);
                upd.Parameters.AddWithValue("@i", item);
                upd.Parameters.AddWithValue("@m", model);
                upd.Parameters.AddWithValue("@p", party);
                upd.Parameters.AddWithValue("@r", (double)inRate);
                if (upd.ExecuteNonQuery() > 0) return;
            }
            using (var ins = con.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText =
                    @"INSERT INTO RateFixPartyRate (Location, Item, VehicleModel, PartyName, InRate)
                      VALUES (@l, @i, @m, @p, @r)";
                ins.Parameters.AddWithValue("@l", loc);
                ins.Parameters.AddWithValue("@i", item);
                ins.Parameters.AddWithValue("@m", model);
                ins.Parameters.AddWithValue("@p", party);
                ins.Parameters.AddWithValue("@r", (double)inRate);
                ins.ExecuteNonQuery();
            }
        }

        // Legacy SaveAll / LoadAll kept for any leftover callers — no-op style map to Diesel Band Murad/Bazar
        public static DataTable LoadAll()
        {
            EnsureSchema();
            return LoadCells();
        }

        public static void SaveAll(
            IEnumerable<(string model,
                decimal nk, decimal az, decimal dealer, decimal customer,
                decimal bazarNk, decimal bazarAz, decimal bazarDealer, decimal bazarCustomer)> rows)
        {
            EnsureSchema();
            RateFixPartyStore.AddParty("Inayat");
            var list = new List<(string, string, string, decimal, decimal, decimal, decimal)>();
            foreach (var row in rows)
            {
                string model = NormalizeModel(row.model);
                list.Add(("Band Murad", "Diesel", model, row.nk, row.customer, row.az, row.dealer));
                list.Add(("Bazar", "Diesel", model, row.bazarNk, row.bazarCustomer, row.bazarAz, row.bazarDealer));
            }
            SaveBlockRates("Inayat", list);
        }
    }
}
