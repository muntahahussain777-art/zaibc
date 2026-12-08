using System;
using System.Collections;
using System.Data;
using System.Data.SQLite;
using ZaibPetroleumService.ProjectConnection;

namespace ZaibPetroleumService.Services
{
    /// <summary>
    /// Roznamcha → Daily Diesel auto sirf In Parties pe.
    /// In Parties: Party ledger ke andar In + Out (Out Name = AZ dikhe, jaise purana NK+AZ).
    /// Baaki customers: koi automatic post nahi. Dealer Amount auto nahi.
    /// </summary>
    internal static class RoznamchaLedgerPoster
    {
        public const string DealerNameHajiAllahBux = "Haji Allah Bux";
        public const string DailyDieselCustomerNk = "NK";
        public const string DailyDieselCustomerAz = "AZ";

        public static void EnsureSchema(SQLiteConnection con)
        {
            if (con == null) return;
            using (var cmd = con.CreateCommand())
            {
                cmd.CommandText =
                    @"CREATE TABLE IF NOT EXISTS RoznamchaPostLink (
                        StockDieselSid INTEGER PRIMARY KEY,
                        PetrolAddPid INTEGER,
                        AzPetrolAddPid INTEGER,
                        AddStockSid INTEGER,
                        CustomerId INTEGER,
                        DealerId INTEGER
                      )";
                cmd.ExecuteNonQuery();
            }
            EnsureLinkColumn(con, "AzPetrolAddPid", "INTEGER");
            EnsureEnteredAtColumns(con);
            VehicleTypeRateStore.EnsureSchema(con);
            RateFixPartyStore.EnsureSchema(con);
            try { CustomerVehicleRateStore.EnsureSchema(con); } catch { }
        }

        private static void EnsureEnteredAtColumns(SQLiteConnection con)
        {
            EnsureTableColumn(con, "StockDiesel", "EnteredAt", "TEXT");
            EnsureTableColumn(con, "PetrolAdd", "EnteredAt", "TEXT");
            EnsureTableColumn(con, "AddStock", "EnteredAt", "TEXT");
        }

        private static void EnsureTableColumn(SQLiteConnection con, string table, string column, string type)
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

        public static string NowEnteredAt()
        {
            return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        }

        private static void EnsureLinkColumn(SQLiteConnection con, string column, string type)
        {
            using (var info = con.CreateCommand())
            {
                info.CommandText = "PRAGMA table_info(RoznamchaPostLink)";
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
                alter.CommandText = "ALTER TABLE RoznamchaPostLink ADD COLUMN " + column + " " + type;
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

        /// <summary>Legacy helper — -Nk / NK detection (UI messages). Posting ab hamesha party In + AZ Out.</summary>
        public static bool IsNkPartyName(string partyName)
        {
            string n = (partyName ?? "").Trim();
            if (n.Length == 0) return false;
            if (string.Equals(n, "NK", StringComparison.OrdinalIgnoreCase)) return true;
            if (n.EndsWith("-Nk", StringComparison.OrdinalIgnoreCase)) return true;
            if (n.IndexOf("-Nk", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>Daily Diesel In customer = Roznamcha party name (NK/-Nk → "NK").</summary>
        public static string ResolveDailyDieselCustomerName(string partyName)
        {
            string party = (partyName ?? "").Trim();
            if (IsNkPartyName(party)) return DailyDieselCustomerNk;
            return party;
        }

        public static void PostAfterRoznamchaSave(
            long stockDieselSid,
            string partyName,
            string vehicle,
            string stockType,
            string stockType2,
            string stockType3,
            decimal amount,
            string note,
            string dateYmd)
        {
            if (stockDieselSid <= 0) return;

            EnsureSchema();

            // DB se name/vehicle/types/date/note — Amount/Rate/Litter Roznamcha pe empty rehte hain.
            // Rate Fix alag form hai; yahan Litter/Rate auto nahi bharte.
            string party = (partyName ?? "").Trim();
            string veh = vehicle ?? "";
            string st1 = stockType ?? "";
            string st2 = stockType2 ?? "";
            string st3 = stockType3 ?? "";
            string nte = note ?? "";
            string date = NormalizeDateYmd(dateYmd);

            try
            {
                DataTable row = MainClass.ExecuteSelectQuery(
                    @"SELECT s.Vehicle, s.Date, s.Note,
                             s.StockType, s.StockType2, s.StockType3, s.SDid,
                             IFNULL(p.PartyName,'') AS PartyName
                      FROM StockDiesel s
                      LEFT JOIN StockPartyName p ON p.Pid = s.SDid
                      WHERE s.SID=@id LIMIT 1",
                    new Hashtable { { "@id", stockDieselSid } });
                if (row != null && row.Rows.Count > 0)
                {
                    DataRow r = row.Rows[0];
                    if (string.IsNullOrWhiteSpace(party))
                        party = Convert.ToString(r["PartyName"]) ?? "";
                    if (string.IsNullOrWhiteSpace(veh))
                        veh = r["Vehicle"] == DBNull.Value ? "" : Convert.ToString(r["Vehicle"]);
                    if (string.IsNullOrWhiteSpace(st1))
                        st1 = r["StockType"] == DBNull.Value ? "" : Convert.ToString(r["StockType"]);
                    if (string.IsNullOrWhiteSpace(st2))
                        st2 = r["StockType2"] == DBNull.Value ? "" : Convert.ToString(r["StockType2"]);
                    if (string.IsNullOrWhiteSpace(st3))
                        st3 = r["StockType3"] == DBNull.Value ? "" : Convert.ToString(r["StockType3"]);
                    if (string.IsNullOrWhiteSpace(nte))
                        nte = r["Note"] == DBNull.Value ? "" : Convert.ToString(r["Note"]);
                    if (string.IsNullOrWhiteSpace(date))
                        date = r["Date"] == DBNull.Value ? "" : Convert.ToString(r["Date"]);
                }
            }
            catch { }

            date = NormalizeDateYmd(date);
            if (string.IsNullOrEmpty(date))
                date = DateTime.Today.ToString("yyyy-MM-dd");

            party = (party ?? "").Trim();
            if (party.Length == 0)
                throw new InvalidOperationException("Roznamcha party/name khali hai — pehle Name select karein.");

            // Sirf In Parties → Daily Diesel auto (In + Out mix, Out Name=AZ). Baaki → kuch nahi.
            string model = VehicleTypeRateStore.NormalizeModel(st3);
            string dieselCustomerName = ResolveDailyDieselCustomerName(party);
            string inPartyMatch = RateFixPartyStore.ResolveInPartyName(party);
            if (string.IsNullOrEmpty(inPartyMatch))
                inPartyMatch = RateFixPartyStore.ResolveInPartyName(dieselCustomerName);

            if (string.IsNullOrEmpty(inPartyMatch))
            {
                // Non–In-Parties: automatic kuch nahi (purane auto-link reh sakte hain — touch nahi)
                return;
            }

            string ledgerName = inPartyMatch; // In + Out dono isi customer pe (AZ sirf display)
            var rates = VehicleTypeRateStore.GetRates(st1, st2, model, ledgerName);
            decimal customerAmount = rates.inRate < 0 ? 0 : rates.inRate;
            decimal azAmount = rates.az < 0 ? 0 : rates.az;

            const decimal emptyRate = 0m;
            const decimal emptyLitter = 0m;

            string saleLoc = string.IsNullOrWhiteSpace(st1) ? null : st1.Trim();
            string saleItem = string.IsNullOrWhiteSpace(st2) ? null : st2.Trim();
            string saleModel = model;
            string postNote = BuildNote(party, nte, stockDieselSid);
            string enteredAt = NowEnteredAt();

            using (var con = new SQLiteConnection(projectconnection.conReturn()))
            {
                con.Open();
                EnsureEnteredAtColumns(con);
                using (var tx = con.BeginTransaction())
                {
                    try
                    {
                        using (var stamp = con.CreateCommand())
                        {
                            stamp.Transaction = tx;
                            stamp.CommandText =
                                @"UPDATE StockDiesel SET EnteredAt=@e
                                  WHERE SID=@id AND (EnteredAt IS NULL OR TRIM(IFNULL(EnteredAt,''))='')";
                            stamp.Parameters.AddWithValue("@e", enteredAt);
                            stamp.Parameters.AddWithValue("@id", stockDieselSid);
                            stamp.ExecuteNonQuery();
                        }
                    }
                    catch { }

                    // Mix ledger = In Parties naam (NK+AZ style: Out bhi isi CustomerId pe)
                    int customerId = EnsureCustomer(con, tx, ledgerName);
                    if (customerId <= 0)
                        throw new InvalidOperationException(
                            "Daily Diesel customer resolve nahi hua: " + ledgerName);

                    try { EnsureCustomer(con, tx, DailyDieselCustomerAz); } catch { }

                    long oldPetrolPid = 0, oldAzPetrolPid = 0, oldStockSid = 0;
                    int oldCustomerId = 0, oldDealerId = 0;
                    LoadLink(con, tx, stockDieselSid,
                        out oldPetrolPid, out oldAzPetrolPid, out oldStockSid, out oldCustomerId, out oldDealerId);

                    // Purana auto Dealer Amount hatao (ab Dealer auto nahi)
                    if (oldStockSid > 0)
                    {
                        try
                        {
                            decimal oldNet = ReadAddStockNet(con, tx, oldStockSid);
                            int rowDealer = ReadAddStockDealer(con, tx, oldStockSid);
                            if (rowDealer <= 0) rowDealer = oldDealerId;
                            if (rowDealer > 0 && oldNet != 0)
                                AdjustDealerDd(con, tx, rowDealer, -oldNet);
                            using (var d = con.CreateCommand())
                            {
                                d.Transaction = tx;
                                d.CommandText = "DELETE FROM AddStock WHERE Sid=@id";
                                d.Parameters.AddWithValue("@id", oldStockSid);
                                d.ExecuteNonQuery();
                            }
                        }
                        catch { }
                        oldStockSid = 0;
                    }

                    // 1) In Parties → In (Amount = In Party rate)
                    long petrolPid = UpsertPetrolAdd(
                        con, tx, oldPetrolPid, customerId, date, veh,
                        emptyLitter, emptyRate, customerAmount, postNote,
                        saleLoc, saleItem, saleModel, "In", enteredAt);

                    // 2) Same customer pe Out (grid pe Name=AZ dikhega, jaise NK+AZ)
                    long azPetrolPid = UpsertPetrolAdd(
                        con, tx, oldAzPetrolPid, customerId, date, veh,
                        emptyLitter, emptyRate, azAmount, postNote,
                        saleLoc, saleItem, saleModel, "Out", enteredAt);

                    SaveLink(con, tx, stockDieselSid, petrolPid, azPetrolPid, 0, customerId, 0);
                    tx.Commit();

                    try
                    {
                        if (oldCustomerId > 0 && oldCustomerId != customerId)
                            BalanceConfirmationService.RecalculateCustomerPetrolBalances(oldCustomerId);
                        BalanceConfirmationService.RecalculateCustomerPetrolBalances(customerId);
                    }
                    catch { }
                }
            }
        }

        /// <summary>Roznamcha delete → linked Daily Diesel + Dealer Amount bhi delete.</summary>
        public static void RemoveAfterRoznamchaDelete(long stockDieselSid)
        {
            if (stockDieselSid <= 0) return;
            try
            {
                EnsureSchema();
                using (var con = new SQLiteConnection(projectconnection.conReturn()))
                {
                    con.Open();
                    LinkRow link = FindLinkByStockSid(con, null, stockDieselSid);
                    if (link == null) return;
                    DeleteLinkedBundle(con, link, deleteStockDiesel: false, deletePetrol: true, deleteAddStock: true);
                }
            }
            catch { }
        }

        /// <summary>Daily Diesel delete → linked Roznamcha + Dealer Amount bhi delete.</summary>
        public static void RemoveAfterPetrolDelete(long petrolPid)
        {
            if (petrolPid <= 0) return;
            try
            {
                EnsureSchema();
                using (var con = new SQLiteConnection(projectconnection.conReturn()))
                {
                    con.Open();
                    LinkRow link = FindLinkByPetrolPid(con, null, petrolPid);
                    if (link == null) return;
                    // Customer In ya AZ Out — dono petrol + Roznamcha + Dealer linked delete
                    DeleteLinkedBundle(con, link, deleteStockDiesel: true, deletePetrol: true, deleteAddStock: true);
                }
            }
            catch { }
        }

        /// <summary>Dealer Amount delete → linked Roznamcha + Daily Diesel bhi delete.</summary>
        public static void RemoveAfterAddStockDelete(long addStockSid)
        {
            if (addStockSid <= 0) return;
            try
            {
                EnsureSchema();
                using (var con = new SQLiteConnection(projectconnection.conReturn()))
                {
                    con.Open();
                    LinkRow link = FindLinkByAddStockSid(con, null, addStockSid);
                    if (link == null) return;
                    DeleteLinkedBundle(con, link, deleteStockDiesel: true, deletePetrol: true, deleteAddStock: false);
                }
            }
            catch { }
        }

        private sealed class LinkRow
        {
            public long StockDieselSid;
            public long PetrolAddPid;
            public long AzPetrolAddPid;
            public long AddStockSid;
            public int CustomerId;
            public int DealerId;
        }

        private static LinkRow FindLinkByStockSid(SQLiteConnection con, SQLiteTransaction tx, long stockSid)
        {
            return ReadLink(con, tx,
                @"SELECT StockDieselSid, PetrolAddPid, IFNULL(AzPetrolAddPid,0) AS AzPetrolAddPid,
                         AddStockSid, CustomerId, DealerId
                  FROM RoznamchaPostLink WHERE StockDieselSid=@k LIMIT 1",
                stockSid);
        }

        private static LinkRow FindLinkByPetrolPid(SQLiteConnection con, SQLiteTransaction tx, long petrolPid)
        {
            return ReadLink(con, tx,
                @"SELECT StockDieselSid, PetrolAddPid, IFNULL(AzPetrolAddPid,0) AS AzPetrolAddPid,
                         AddStockSid, CustomerId, DealerId
                  FROM RoznamchaPostLink
                  WHERE PetrolAddPid=@k OR IFNULL(AzPetrolAddPid,0)=@k
                  LIMIT 1",
                petrolPid);
        }

        private static LinkRow FindLinkByAddStockSid(SQLiteConnection con, SQLiteTransaction tx, long addStockSid)
        {
            return ReadLink(con, tx,
                @"SELECT StockDieselSid, PetrolAddPid, IFNULL(AzPetrolAddPid,0) AS AzPetrolAddPid,
                         AddStockSid, CustomerId, DealerId
                  FROM RoznamchaPostLink WHERE AddStockSid=@k LIMIT 1",
                addStockSid);
        }

        private static LinkRow ReadLink(SQLiteConnection con, SQLiteTransaction tx, string sql, long key)
        {
            using (var cmd = con.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.Parameters.AddWithValue("@k", key);
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read()) return null;
                    var link = new LinkRow();
                    if (r["StockDieselSid"] != DBNull.Value) link.StockDieselSid = Convert.ToInt64(r["StockDieselSid"]);
                    if (r["PetrolAddPid"] != DBNull.Value) link.PetrolAddPid = Convert.ToInt64(r["PetrolAddPid"]);
                    try
                    {
                        if (r["AzPetrolAddPid"] != DBNull.Value)
                            link.AzPetrolAddPid = Convert.ToInt64(r["AzPetrolAddPid"]);
                    }
                    catch { }
                    if (r["AddStockSid"] != DBNull.Value) link.AddStockSid = Convert.ToInt64(r["AddStockSid"]);
                    if (r["CustomerId"] != DBNull.Value) link.CustomerId = Convert.ToInt32(r["CustomerId"]);
                    if (r["DealerId"] != DBNull.Value) link.DealerId = Convert.ToInt32(r["DealerId"]);
                    return link;
                }
            }
        }

        private static void DeleteLinkedBundle(
            SQLiteConnection con, LinkRow link,
            bool deleteStockDiesel, bool deletePetrol, bool deleteAddStock)
        {
            if (link == null) return;
            int custId = link.CustomerId;
            int dealerId = link.DealerId;
            int azCustId = 0;

            using (var tx = con.BeginTransaction())
            {
                if (deletePetrol && link.AzPetrolAddPid > 0)
                {
                    try
                    {
                        using (var find = con.CreateCommand())
                        {
                            find.Transaction = tx;
                            find.CommandText = "SELECT CustomerId FROM PetrolAdd WHERE pid=@id LIMIT 1";
                            find.Parameters.AddWithValue("@id", link.AzPetrolAddPid);
                            object o = find.ExecuteScalar();
                            if (o != null && o != DBNull.Value) azCustId = Convert.ToInt32(o);
                        }
                    }
                    catch { }
                }

                // Dealer Amount
                if (deleteAddStock && link.AddStockSid > 0)
                {
                    decimal oldNet = ReadAddStockNet(con, tx, link.AddStockSid);
                    int rowDealer = ReadAddStockDealer(con, tx, link.AddStockSid);
                    if (rowDealer > 0) dealerId = rowDealer;
                    if (dealerId > 0 && oldNet != 0)
                        AdjustDealerDd(con, tx, dealerId, -oldNet);

                    using (var d = con.CreateCommand())
                    {
                        d.Transaction = tx;
                        d.CommandText = "DELETE FROM AddStock WHERE Sid=@id";
                        d.Parameters.AddWithValue("@id", link.AddStockSid);
                        d.ExecuteNonQuery();
                    }
                }

                // Daily Diesel — customer/NK + AZ (dono)
                if (deletePetrol)
                {
                    if (link.PetrolAddPid > 0)
                    {
                        using (var d = con.CreateCommand())
                        {
                            d.Transaction = tx;
                            d.CommandText = "DELETE FROM PetrolAdd WHERE pid=@id";
                            d.Parameters.AddWithValue("@id", link.PetrolAddPid);
                            d.ExecuteNonQuery();
                        }
                    }
                    if (link.AzPetrolAddPid > 0)
                    {
                        using (var d = con.CreateCommand())
                        {
                            d.Transaction = tx;
                            d.CommandText = "DELETE FROM PetrolAdd WHERE pid=@id";
                            d.Parameters.AddWithValue("@id", link.AzPetrolAddPid);
                            d.ExecuteNonQuery();
                        }
                    }
                }

                // Roznamcha
                if (deleteStockDiesel && link.StockDieselSid > 0)
                {
                    using (var d = con.CreateCommand())
                    {
                        d.Transaction = tx;
                        d.CommandText = "DELETE FROM StockDiesel WHERE SID=@id";
                        d.Parameters.AddWithValue("@id", link.StockDieselSid);
                        d.ExecuteNonQuery();
                    }
                }

                using (var d = con.CreateCommand())
                {
                    d.Transaction = tx;
                    d.CommandText = "DELETE FROM RoznamchaPostLink WHERE StockDieselSid=@s";
                    d.Parameters.AddWithValue("@s", link.StockDieselSid);
                    d.ExecuteNonQuery();
                }

                tx.Commit();
            }

            try
            {
                if (custId > 0)
                    BalanceConfirmationService.RecalculateCustomerPetrolBalances(custId);
                if (azCustId > 0 && azCustId != custId)
                    BalanceConfirmationService.RecalculateCustomerPetrolBalances(azCustId);
            }
            catch { }
        }

        private static string NormalizeDateYmd(string dateYmd)
        {
            string s = (dateYmd ?? "").Trim();
            if (s.Length >= 10) s = s.Substring(0, 10);
            if (DateTime.TryParse(s, out DateTime dt))
                return dt.ToString("yyyy-MM-dd");
            return s;
        }

        /// <summary>
        /// Sirf In Parties Roznamcha → Daily Diesel (In+AZ-Out mix) refresh.
        /// </summary>
        public static int RepairMissingPosts(int lastDays = 14)
        {
            if (lastDays < 1) lastDays = 14;
            EnsureSchema();
            int posted = 0;
            try
            {
                string since = DateTime.Today.AddDays(-lastDays).ToString("yyyy-MM-dd");
                DataTable dt = MainClass.ExecuteSelectQuery(
                    @"SELECT s.SID, s.Vehicle, s.Date, s.Note,
                             s.StockType, s.StockType2, s.StockType3,
                             IFNULL(p.PartyName,'') AS PartyName,
                             IFNULL(l.StockDieselSid,0) AS Linked,
                             IFNULL(l.AzPetrolAddPid,0) AS AzPid,
                             IFNULL(pa.Amount,0) AS PaAmount
                      FROM StockDiesel s
                      LEFT JOIN StockPartyName p ON p.Pid = s.SDid
                      LEFT JOIN RoznamchaPostLink l ON l.StockDieselSid = s.SID
                      LEFT JOIN PetrolAdd pa ON pa.pid = l.PetrolAddPid
                      WHERE date(s.Date) >= date(@since)
                      ORDER BY s.SID ASC
                      LIMIT 500",
                    new Hashtable { { "@since", since } });
                if (dt == null || dt.Rows.Count == 0) return 0;

                foreach (DataRow r in dt.Rows)
                {
                    try
                    {
                        string partyName = Convert.ToString(r["PartyName"]) ?? "";
                        if (!RateFixPartyStore.IsInParty(partyName)) continue;

                        long linked = Convert.ToInt64(r["Linked"]);
                        long azPid = Convert.ToInt64(r["AzPid"]);
                        decimal paAmt = Convert.ToDecimal(r["PaAmount"]);
                        bool needs = linked == 0 || paAmt == 0 || azPid == 0;
                        if (!needs) continue;

                        long sid = Convert.ToInt64(r["SID"]);
                        PostAfterRoznamchaSave(
                            sid,
                            partyName,
                            r["Vehicle"] == DBNull.Value ? "" : Convert.ToString(r["Vehicle"]),
                            r["StockType"] == DBNull.Value ? "" : Convert.ToString(r["StockType"]),
                            r["StockType2"] == DBNull.Value ? "" : Convert.ToString(r["StockType2"]),
                            r["StockType3"] == DBNull.Value ? "" : Convert.ToString(r["StockType3"]),
                            0m,
                            r["Note"] == DBNull.Value ? "" : Convert.ToString(r["Note"]),
                            r["Date"] == DBNull.Value ? "" : Convert.ToString(r["Date"]));
                        posted++;
                    }
                    catch { }
                }
            }
            catch { }
            return posted;
        }

        private static string BuildNote(string party, string note, long sid)
        {
            string p = (party ?? "").Trim();
            string n = (note ?? "").Trim();
            string baseNote = string.IsNullOrEmpty(n) ? ("Roznamcha #" + sid) : n;
            if (!string.IsNullOrEmpty(p) && baseNote.IndexOf(p, StringComparison.OrdinalIgnoreCase) < 0)
                baseNote = p + " | " + baseNote;
            if (baseNote.IndexOf("Roznamcha #", StringComparison.OrdinalIgnoreCase) < 0)
                baseNote = baseNote + " | RZ#" + sid;
            return baseNote;
        }

        private static int EnsureCustomer(SQLiteConnection con, SQLiteTransaction tx, string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return 0;
            using (var find = con.CreateCommand())
            {
                find.Transaction = tx;
                find.CommandText =
                    "SELECT id FROM AddCustomer WHERE TRIM(IFNULL(Name,'')) = @n COLLATE NOCASE LIMIT 1";
                find.Parameters.AddWithValue("@n", name);
                object o = find.ExecuteScalar();
                if (o != null && o != DBNull.Value)
                    return Convert.ToInt32(o);
            }
            using (var ins = con.CreateCommand())
            {
                ins.Transaction = tx;
                // Minimal insert — columns vary; try common set
                try
                {
                    ins.CommandText =
                        "INSERT INTO AddCustomer (Name, Mobile, Date) VALUES (@n, @m, @d)";
                    ins.Parameters.AddWithValue("@n", name);
                    ins.Parameters.AddWithValue("@m", "");
                    ins.Parameters.AddWithValue("@d", DateTime.Today.ToString("yyyy-MM-dd"));
                    ins.ExecuteNonQuery();
                }
                catch
                {
                    ins.Parameters.Clear();
                    try
                    {
                        ins.CommandText = "INSERT INTO AddCustomer (Name, Date) VALUES (@n, @d)";
                        ins.Parameters.AddWithValue("@n", name);
                        ins.Parameters.AddWithValue("@d", DateTime.Today.ToString("yyyy-MM-dd"));
                        ins.ExecuteNonQuery();
                    }
                    catch
                    {
                        ins.Parameters.Clear();
                        ins.CommandText = "INSERT INTO AddCustomer (Name) VALUES (@n)";
                        ins.Parameters.AddWithValue("@n", name);
                        ins.ExecuteNonQuery();
                    }
                }
                return (int)con.LastInsertRowId;
            }
        }

        private static int EnsureDealerHajiAllahBux(SQLiteConnection con, SQLiteTransaction tx)
        {
            using (var find = con.CreateCommand())
            {
                find.Transaction = tx;
                find.CommandText =
                    "SELECT Did FROM AddDealer WHERE TRIM(IFNULL(DealerName,'')) = @n COLLATE NOCASE LIMIT 1";
                find.Parameters.AddWithValue("@n", DealerNameHajiAllahBux);
                object o = find.ExecuteScalar();
                if (o != null && o != DBNull.Value)
                    return Convert.ToInt32(o);
            }
            using (var ins = con.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText =
                    "INSERT INTO AddDealer (DealerName, DDAmount, DAmount, Date, SyncDirty, UpdatedAt) " +
                    "VALUES (@n, 0, 0, @d, 1, strftime('%Y-%m-%dT%H:%M:%fZ','now'))";
                ins.Parameters.AddWithValue("@n", DealerNameHajiAllahBux);
                ins.Parameters.AddWithValue("@d", DateTime.Today.ToString("yyyy-MM-dd"));
                try
                {
                    ins.ExecuteNonQuery();
                }
                catch
                {
                    ins.Parameters.Clear();
                    ins.CommandText =
                        "INSERT INTO AddDealer (DealerName, DDAmount, DAmount, Date) VALUES (@n, 0, 0, @d)";
                    ins.Parameters.AddWithValue("@n", DealerNameHajiAllahBux);
                    ins.Parameters.AddWithValue("@d", DateTime.Today.ToString("yyyy-MM-dd"));
                    ins.ExecuteNonQuery();
                }
                return (int)con.LastInsertRowId;
            }
        }

        private static void LoadLink(
            SQLiteConnection con, SQLiteTransaction tx, long stockSid,
            out long petrolPid, out long azPetrolPid, out long addStockSid, out int customerId, out int dealerId)
        {
            petrolPid = 0; azPetrolPid = 0; addStockSid = 0; customerId = 0; dealerId = 0;
            using (var cmd = con.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText =
                    @"SELECT PetrolAddPid, IFNULL(AzPetrolAddPid,0) AS AzPetrolAddPid,
                             AddStockSid, CustomerId, DealerId
                      FROM RoznamchaPostLink WHERE StockDieselSid=@s LIMIT 1";
                cmd.Parameters.AddWithValue("@s", stockSid);
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read()) return;
                    if (r["PetrolAddPid"] != DBNull.Value) petrolPid = Convert.ToInt64(r["PetrolAddPid"]);
                    if (r["AzPetrolAddPid"] != DBNull.Value) azPetrolPid = Convert.ToInt64(r["AzPetrolAddPid"]);
                    if (r["AddStockSid"] != DBNull.Value) addStockSid = Convert.ToInt64(r["AddStockSid"]);
                    if (r["CustomerId"] != DBNull.Value) customerId = Convert.ToInt32(r["CustomerId"]);
                    if (r["DealerId"] != DBNull.Value) dealerId = Convert.ToInt32(r["DealerId"]);
                }
            }
        }

        private static void SaveLink(
            SQLiteConnection con, SQLiteTransaction tx,
            long stockSid, long petrolPid, long azPetrolPid, long addStockSid, int customerId, int dealerId)
        {
            using (var upd = con.CreateCommand())
            {
                upd.Transaction = tx;
                upd.CommandText =
                    @"UPDATE RoznamchaPostLink SET
                        PetrolAddPid=@p, AzPetrolAddPid=@az, AddStockSid=@a, CustomerId=@c, DealerId=@d
                      WHERE StockDieselSid=@s";
                upd.Parameters.AddWithValue("@s", stockSid);
                upd.Parameters.AddWithValue("@p", petrolPid);
                upd.Parameters.AddWithValue("@az", azPetrolPid > 0 ? (object)azPetrolPid : DBNull.Value);
                upd.Parameters.AddWithValue("@a", addStockSid);
                upd.Parameters.AddWithValue("@c", customerId);
                upd.Parameters.AddWithValue("@d", dealerId);
                if (upd.ExecuteNonQuery() > 0) return;
            }
            using (var ins = con.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText =
                    @"INSERT INTO RoznamchaPostLink
                        (StockDieselSid, PetrolAddPid, AzPetrolAddPid, AddStockSid, CustomerId, DealerId)
                      VALUES (@s, @p, @az, @a, @c, @d)";
                ins.Parameters.AddWithValue("@s", stockSid);
                ins.Parameters.AddWithValue("@p", petrolPid);
                ins.Parameters.AddWithValue("@az", azPetrolPid > 0 ? (object)azPetrolPid : DBNull.Value);
                ins.Parameters.AddWithValue("@a", addStockSid);
                ins.Parameters.AddWithValue("@c", customerId);
                ins.Parameters.AddWithValue("@d", dealerId);
                ins.ExecuteNonQuery();
            }
        }

        private static long UpsertPetrolAdd(
            SQLiteConnection con, SQLiteTransaction tx, long existingPid,
            int customerId, string dateYmd, string vehicle,
            decimal litter, decimal rate, decimal amount, string note,
            string saleLoc, string saleItem, string saleModel, string saleInOut,
            string enteredAt)
        {
            decimal balance = amount; // credit 0
            bool exists = existingPid > 0 && RowExists(con, tx, "PetrolAdd", "pid", existingPid);
            string eAt = string.IsNullOrWhiteSpace(enteredAt) ? NowEnteredAt() : enteredAt;

            using (var cmd = con.CreateCommand())
            {
                cmd.Transaction = tx;
                if (!exists)
                {
                    cmd.CommandText =
                        @"INSERT INTO PetrolAdd
                            (CustomerId, Date, ReceiptNo, vehicle, Litter, Rate, Advance, Amount, Credit, Balance, Note,
                             IsInitialEntry, SaleLocation, SaleItem, SaleVehicleModel, SaleInOut, EnteredAt, SyncDirty, UpdatedAt)
                          VALUES
                            (@cid, @date, '', @veh, @lit, @rate, 0, @amt, 0, @bal, @note,
                             1, @loc, @item, @model, @inout, @entered, 1, strftime('%Y-%m-%dT%H:%M:%fZ','now'))";
                }
                else
                {
                    cmd.CommandText =
                        @"UPDATE PetrolAdd SET
                            CustomerId=@cid, Date=@date, vehicle=@veh, Litter=@lit, Rate=@rate,
                            Advance=0, Amount=@amt, Credit=0, Balance=@bal, Note=@note, IsInitialEntry=1,
                            SaleLocation=@loc, SaleItem=@item, SaleVehicleModel=@model, SaleInOut=@inout,
                            SyncDirty=1, UpdatedAt=strftime('%Y-%m-%dT%H:%M:%fZ','now')
                          WHERE pid=@pid";
                    cmd.Parameters.AddWithValue("@pid", existingPid);
                }

                cmd.Parameters.AddWithValue("@cid", customerId);
                cmd.Parameters.AddWithValue("@date", dateYmd);
                cmd.Parameters.AddWithValue("@veh", string.IsNullOrWhiteSpace(vehicle) ? (object)DBNull.Value : vehicle.Trim());
                cmd.Parameters.AddWithValue("@lit", (double)litter);
                cmd.Parameters.AddWithValue("@rate", (double)rate);
                cmd.Parameters.AddWithValue("@amt", (double)amount);
                cmd.Parameters.AddWithValue("@bal", (double)balance);
                cmd.Parameters.AddWithValue("@note", note ?? "");
                cmd.Parameters.AddWithValue("@loc", string.IsNullOrWhiteSpace(saleLoc) ? (object)DBNull.Value : saleLoc);
                cmd.Parameters.AddWithValue("@item", string.IsNullOrWhiteSpace(saleItem) ? (object)DBNull.Value : saleItem);
                cmd.Parameters.AddWithValue("@model", string.IsNullOrWhiteSpace(saleModel) ? (object)DBNull.Value : saleModel);
                cmd.Parameters.AddWithValue("@inout", saleInOut ?? "In");
                if (!exists)
                    cmd.Parameters.AddWithValue("@entered", eAt);

                try
                {
                    cmd.ExecuteNonQuery();
                }
                catch
                {
                    // Sync / EnteredAt columns missing pe fallback
                    cmd.Parameters.Clear();
                    if (!exists)
                    {
                        cmd.CommandText =
                            @"INSERT INTO PetrolAdd
                                (CustomerId, Date, ReceiptNo, vehicle, Litter, Rate, Advance, Amount, Credit, Balance, Note,
                                 IsInitialEntry, SaleLocation, SaleItem, SaleVehicleModel, SaleInOut)
                              VALUES
                                (@cid, @date, '', @veh, @lit, @rate, 0, @amt, 0, @bal, @note,
                                 1, @loc, @item, @model, @inout)";
                    }
                    else
                    {
                        cmd.CommandText =
                            @"UPDATE PetrolAdd SET
                                CustomerId=@cid, Date=@date, vehicle=@veh, Litter=@lit, Rate=@rate,
                                Advance=0, Amount=@amt, Credit=0, Balance=@bal, Note=@note, IsInitialEntry=1,
                                SaleLocation=@loc, SaleItem=@item, SaleVehicleModel=@model, SaleInOut=@inout
                              WHERE pid=@pid";
                        cmd.Parameters.AddWithValue("@pid", existingPid);
                    }
                    cmd.Parameters.AddWithValue("@cid", customerId);
                    cmd.Parameters.AddWithValue("@date", dateYmd);
                    cmd.Parameters.AddWithValue("@veh", string.IsNullOrWhiteSpace(vehicle) ? (object)DBNull.Value : vehicle.Trim());
                    cmd.Parameters.AddWithValue("@lit", (double)litter);
                    cmd.Parameters.AddWithValue("@rate", (double)rate);
                    cmd.Parameters.AddWithValue("@amt", (double)amount);
                    cmd.Parameters.AddWithValue("@bal", (double)balance);
                    cmd.Parameters.AddWithValue("@note", note ?? "");
                    cmd.Parameters.AddWithValue("@loc", string.IsNullOrWhiteSpace(saleLoc) ? (object)DBNull.Value : saleLoc);
                    cmd.Parameters.AddWithValue("@item", string.IsNullOrWhiteSpace(saleItem) ? (object)DBNull.Value : saleItem);
                    cmd.Parameters.AddWithValue("@model", string.IsNullOrWhiteSpace(saleModel) ? (object)DBNull.Value : saleModel);
                    cmd.Parameters.AddWithValue("@inout", saleInOut ?? "In");
                    cmd.ExecuteNonQuery();
                }

                return exists ? existingPid : con.LastInsertRowId;
            }
        }

        private static long UpsertAddStock(
            SQLiteConnection con, SQLiteTransaction tx, long existingSid, int oldDealerId, int dealerId,
            string dateYmd, string vehicle,
            decimal litter, decimal rate, decimal amount, string note,
            string saleLoc, string saleItem, string saleModel, string saleInOut,
            string enteredAt)
        {
            decimal newNet = amount; // credit 0
            bool exists = existingSid > 0 && RowExists(con, tx, "AddStock", "Sid", existingSid);
            decimal oldNet = exists ? ReadAddStockNet(con, tx, existingSid) : 0m;
            int authOldDealer = exists ? ReadAddStockDealer(con, tx, existingSid) : oldDealerId;
            string eAt = string.IsNullOrWhiteSpace(enteredAt) ? NowEnteredAt() : enteredAt;

            using (var cmd = con.CreateCommand())
            {
                cmd.Transaction = tx;
                if (!exists)
                {
                    cmd.CommandText =
                        @"INSERT INTO AddStock
                            (Vehicle, Rate, AddDisel, Date, DealerId, Note, Credit, Amount,
                             SaleLocation, SaleItem, SaleVehicleModel, SaleInOut, EnteredAt, SyncDirty, UpdatedAt)
                          VALUES
                            (@veh, @rate, @lit, @date, @did, @note, 0, @amt,
                             @loc, @item, @model, @inout, @entered, 1, strftime('%Y-%m-%dT%H:%M:%fZ','now'))";
                }
                else
                {
                    cmd.CommandText =
                        @"UPDATE AddStock SET
                            Vehicle=@veh, Rate=@rate, AddDisel=@lit, Date=@date, DealerId=@did, Note=@note,
                            Credit=0, Amount=@amt, SaleLocation=@loc, SaleItem=@item,
                            SaleVehicleModel=@model, SaleInOut=@inout,
                            SyncDirty=1, UpdatedAt=strftime('%Y-%m-%dT%H:%M:%fZ','now')
                          WHERE Sid=@sid";
                    cmd.Parameters.AddWithValue("@sid", existingSid);
                }

                cmd.Parameters.AddWithValue("@veh", string.IsNullOrWhiteSpace(vehicle) ? (object)DBNull.Value : vehicle.Trim());
                cmd.Parameters.AddWithValue("@rate", (double)rate);
                cmd.Parameters.AddWithValue("@lit", (double)litter);
                cmd.Parameters.AddWithValue("@date", dateYmd);
                cmd.Parameters.AddWithValue("@did", dealerId);
                cmd.Parameters.AddWithValue("@note", note ?? "");
                cmd.Parameters.AddWithValue("@amt", (double)amount);
                cmd.Parameters.AddWithValue("@loc", string.IsNullOrWhiteSpace(saleLoc) ? (object)DBNull.Value : saleLoc);
                cmd.Parameters.AddWithValue("@item", string.IsNullOrWhiteSpace(saleItem) ? (object)DBNull.Value : saleItem);
                cmd.Parameters.AddWithValue("@model", string.IsNullOrWhiteSpace(saleModel) ? (object)DBNull.Value : saleModel);
                cmd.Parameters.AddWithValue("@inout", saleInOut ?? "In");
                if (!exists)
                    cmd.Parameters.AddWithValue("@entered", eAt);

                try { cmd.ExecuteNonQuery(); }
                catch
                {
                    cmd.Parameters.Clear();
                    if (!exists)
                    {
                        cmd.CommandText =
                            @"INSERT INTO AddStock
                                (Vehicle, Rate, AddDisel, Date, DealerId, Note, Credit, Amount,
                                 SaleLocation, SaleItem, SaleVehicleModel, SaleInOut)
                              VALUES
                                (@veh, @rate, @lit, @date, @did, @note, 0, @amt,
                                 @loc, @item, @model, @inout)";
                    }
                    else
                    {
                        cmd.CommandText =
                            @"UPDATE AddStock SET
                                Vehicle=@veh, Rate=@rate, AddDisel=@lit, Date=@date, DealerId=@did, Note=@note,
                                Credit=0, Amount=@amt, SaleLocation=@loc, SaleItem=@item,
                                SaleVehicleModel=@model, SaleInOut=@inout
                              WHERE Sid=@sid";
                        cmd.Parameters.AddWithValue("@sid", existingSid);
                    }
                    cmd.Parameters.AddWithValue("@veh", string.IsNullOrWhiteSpace(vehicle) ? (object)DBNull.Value : vehicle.Trim());
                    cmd.Parameters.AddWithValue("@rate", (double)rate);
                    cmd.Parameters.AddWithValue("@lit", (double)litter);
                    cmd.Parameters.AddWithValue("@date", dateYmd);
                    cmd.Parameters.AddWithValue("@did", dealerId);
                    cmd.Parameters.AddWithValue("@note", note ?? "");
                    cmd.Parameters.AddWithValue("@amt", (double)amount);
                    cmd.Parameters.AddWithValue("@loc", string.IsNullOrWhiteSpace(saleLoc) ? (object)DBNull.Value : saleLoc);
                    cmd.Parameters.AddWithValue("@item", string.IsNullOrWhiteSpace(saleItem) ? (object)DBNull.Value : saleItem);
                    cmd.Parameters.AddWithValue("@model", string.IsNullOrWhiteSpace(saleModel) ? (object)DBNull.Value : saleModel);
                    cmd.Parameters.AddWithValue("@inout", saleInOut ?? "In");
                    cmd.ExecuteNonQuery();
                }

                long sid = exists ? existingSid : con.LastInsertRowId;

                // DDAmount adjust
                if (!exists)
                {
                    if (dealerId > 0 && newNet != 0)
                        AdjustDealerDd(con, tx, dealerId, newNet);
                }
                else if (authOldDealer == dealerId)
                {
                    AdjustDealerDd(con, tx, dealerId, newNet - oldNet);
                }
                else
                {
                    if (authOldDealer > 0 && oldNet != 0)
                        AdjustDealerDd(con, tx, authOldDealer, -oldNet);
                    if (dealerId > 0 && newNet != 0)
                        AdjustDealerDd(con, tx, dealerId, newNet);
                }

                return sid;
            }
        }

        private static void AdjustDealerDd(SQLiteConnection con, SQLiteTransaction tx, int dealerId, decimal delta)
        {
            if (dealerId <= 0 || delta == 0) return;
            using (var u = con.CreateCommand())
            {
                u.Transaction = tx;
                u.CommandText = "UPDATE AddDealer SET DDAmount = IFNULL(DDAmount,0) + @d WHERE Did=@id";
                u.Parameters.AddWithValue("@d", (double)delta);
                u.Parameters.AddWithValue("@id", dealerId);
                u.ExecuteNonQuery();
            }
        }

        private static bool RowExists(SQLiteConnection con, SQLiteTransaction tx, string table, string pk, long id)
        {
            using (var cmd = con.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = $"SELECT 1 FROM {table} WHERE {pk}=@id LIMIT 1";
                cmd.Parameters.AddWithValue("@id", id);
                return cmd.ExecuteScalar() != null;
            }
        }

        private static decimal ReadAddStockNet(SQLiteConnection con, SQLiteTransaction tx, long sid)
        {
            using (var cmd = con.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT IFNULL(Amount,0) - IFNULL(Credit,0) FROM AddStock WHERE Sid=@id";
                cmd.Parameters.AddWithValue("@id", sid);
                object o = cmd.ExecuteScalar();
                if (o == null || o == DBNull.Value) return 0;
                return Convert.ToDecimal(o);
            }
        }

        private static int ReadAddStockDealer(SQLiteConnection con, SQLiteTransaction tx, long sid)
        {
            using (var cmd = con.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "SELECT DealerId FROM AddStock WHERE Sid=@id";
                cmd.Parameters.AddWithValue("@id", sid);
                object o = cmd.ExecuteScalar();
                if (o == null || o == DBNull.Value) return 0;
                return Convert.ToInt32(o);
            }
        }

        public static string GetPartyNameBySDid(int sDid)
        {
            if (sDid <= 0) return "";
            try
            {
                DataTable dt = MainClass.ExecuteSelectQuery(
                    "SELECT PartyName FROM StockPartyName WHERE Pid=@id LIMIT 1",
                    new Hashtable { { "@id", sDid } });
                if (dt != null && dt.Rows.Count > 0)
                    return (dt.Rows[0]["PartyName"]?.ToString() ?? "").Trim();
            }
            catch { }
            return "";
        }
    }
}
