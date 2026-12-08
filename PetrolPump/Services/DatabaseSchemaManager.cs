using System;
using System.Collections.Generic;
using System.Data.SQLite;

namespace ZaibPetroleumService.Services
{
    public static class DatabaseSchemaManager
    {
        public static void EnsureProfessionalSchema(SQLiteConnection connection)
        {
            EnsureTable(connection, "AuditLog", @"
                CREATE TABLE IF NOT EXISTS AuditLog (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    ActionTime TEXT NOT NULL,
                    UserName TEXT,
                    UserRole TEXT,
                    ActionType TEXT,
                    TableName TEXT,
                    RecordId TEXT,
                    QuerySummary TEXT,
                    Details TEXT
                );");

            EnsureTable(connection, "RolePermissions", @"
                CREATE TABLE IF NOT EXISTS RolePermissions (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    RoleName TEXT NOT NULL,
                    FormKey TEXT NOT NULL,
                    CanAccess INTEGER NOT NULL DEFAULT 1,
                    UNIQUE(RoleName, FormKey)
                );");

            EnsureColumn(connection, "BankTransactions", "BankName", "TEXT");
            EnsureColumn(connection, "tblUser", "uRole", "TEXT DEFAULT 'Admin'");
            // Stock (StockDiesel) category — Type / Type2 / Type3 (VIP only; sync payload untouched)
            EnsureColumn(connection, "StockDiesel", "StockType", "TEXT");
            EnsureColumn(connection, "StockDiesel", "StockType2", "TEXT");
            EnsureColumn(connection, "StockDiesel", "StockType3", "TEXT");
            EnsureColumn(connection, "StockDiesel", "EnteredAt", "TEXT");

            // Daily Diesel Sales VIP — Location / Item / Vehicle Model / InOut (local only; sync payload untouched)
            EnsureColumn(connection, "PetrolAdd", "SaleLocation", "TEXT");
            EnsureColumn(connection, "PetrolAdd", "SaleItem", "TEXT");
            EnsureColumn(connection, "PetrolAdd", "SaleVehicleModel", "TEXT");
            EnsureColumn(connection, "PetrolAdd", "SaleInOut", "TEXT");
            EnsureColumn(connection, "PetrolAdd", "EnteredAt", "TEXT");

            // DealerAmount (AddStock) VIP — Credit / Amount / Location / Item / Vehicle Model / InOut (local; sync untouched)
            EnsureColumn(connection, "AddStock", "Credit", "REAL DEFAULT 0");
            EnsureColumn(connection, "AddStock", "Amount", "REAL DEFAULT 0");
            EnsureColumn(connection, "AddStock", "SaleLocation", "TEXT");
            EnsureColumn(connection, "AddStock", "SaleItem", "TEXT");
            EnsureColumn(connection, "AddStock", "SaleVehicleModel", "TEXT");
            EnsureColumn(connection, "AddStock", "SaleInOut", "TEXT");
            EnsureColumn(connection, "AddStock", "EnteredAt", "TEXT");
            // Purani entries → In (sirf blank/NULL; Amount/Credit/DDAmount touch nahi)
            try
            {
                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText =
                        "UPDATE AddStock SET SaleInOut='In' WHERE SaleInOut IS NULL OR TRIM(IFNULL(SaleInOut,''))=''";
                    cmd.ExecuteNonQuery();
                }
            }
            catch { }

            // Stock names — AddDealer se bilkul alag (SDid → StockPartyName.Pid)
            EnsureTable(connection, "StockPartyName", @"
                CREATE TABLE IF NOT EXISTS StockPartyName (
                    Pid INTEGER PRIMARY KEY AUTOINCREMENT,
                    PartyName TEXT NOT NULL,
                    Date TEXT
                );");
            EnsureDefaultStockParty(connection, "RozNamcha");

            // Roznamcha → Daily Diesel + Dealer Amount rates / post links (local only)
            try { RateFixPartyStore.EnsureSchema(connection); } catch { }
            try { DailyDieselAzAttachStore.EnsureSchema(connection); } catch { }
            try { VehicleTypeRateStore.EnsureSchema(connection); } catch { }
            try { CustomerVehicleRateStore.EnsureSchema(connection); } catch { }
            try { RoznamchaLedgerPoster.EnsureSchema(connection); } catch { }

            // Bul Mal — local only (sync whitelist mein NAHI)
            EnsureTable(connection, "BulMalOwner", @"
                CREATE TABLE IF NOT EXISTS BulMalOwner (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name TEXT NOT NULL,
                    Date TEXT
                );");
            EnsureTable(connection, "BulMalEntry", @"
                CREATE TABLE IF NOT EXISTS BulMalEntry (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    OwnerId INTEGER NOT NULL,
                    Date TEXT,
                    Type TEXT,
                    Amount REAL DEFAULT 0,
                    Note TEXT
                );");
            EnsureBulMalPermission(connection);
            InsertPerm(connection, "Admin", "frmDealerAmountCombinedView", 1);
            InsertPerm(connection, "Manager", "frmDealerAmountCombinedView", 1);

            // Sync columns for Supabase / local QR (Mobile ↔ PC)
            string[] syncTables =
            {
                "AddCustomer","PetrolAdd","AddDealer","DieselLedgerCredit","AddStock",
                "DieselLedgerDebit","StockDiesel","StockPartyName","BankTransactions","Expensetable"
            };
            foreach (string t in syncTables)
            {
                EnsureColumn(connection, t, "SyncId", "TEXT");
                EnsureColumn(connection, t, "UpdatedAt", "TEXT");
                EnsureColumn(connection, t, "SyncDirty", "INTEGER DEFAULT 1");
            }

            SeedDefaultPermissions(connection);

            // Daily Diesel: saari entries NK ke andar; AZ alag ledger nahi
            EnsureDefaultCustomer(connection, "NK");
            EnsureDefaultCustomer(connection, "AZ"); // sirf Out pe Name dikhane ke liye (entries AZ pe nahi)
            RemapAzPetrolEntriesBackToNk(connection);
        }

        /// <summary>
        /// AddCustomer mein naam missing ho to INSERT only — existing rows/IDs touch nahi.
        /// </summary>
        public static void EnsureDefaultCustomer(SQLiteConnection connection, string customerName)
        {
            if (connection == null || string.IsNullOrWhiteSpace(customerName)) return;
            if (!TableExists(connection, "AddCustomer")) return;

            string name = customerName.Trim();
            using (SQLiteCommand find = new SQLiteCommand(
                "SELECT id FROM AddCustomer WHERE TRIM(IFNULL(Name,'')) = @n COLLATE NOCASE LIMIT 1",
                connection))
            {
                find.Parameters.AddWithValue("@n", name);
                object found = find.ExecuteScalar();
                if (found != null && found != DBNull.Value)
                    return;
            }

            using (SQLiteCommand ins = new SQLiteCommand(
                "INSERT INTO AddCustomer (Name, Mobile, Date) VALUES (@name, @mobile, @date)", connection))
            {
                ins.Parameters.AddWithValue("@name", name);
                ins.Parameters.AddWithValue("@mobile", "");
                ins.Parameters.AddWithValue("@date", DateTime.Now.ToString("yyyy-MM-dd"));
                ins.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Galati se AZ CustomerId pe chali Out entries base ledger pe lao.
        /// Same-date unique attach/In-Party In → us customer pe; warna NK.
        /// Blind AZ→NK pehle attach Outs ko NK pe bhej deta tha.
        /// </summary>
        private static void RemapAzPetrolEntriesBackToNk(SQLiteConnection connection)
        {
            if (connection == null || !TableExists(connection, "PetrolAdd")) return;
            if (!TableExists(connection, "AddCustomer")) return;

            try
            {
                long nkId = 0, azId = 0;
                using (var find = connection.CreateCommand())
                {
                    find.CommandText =
                        "SELECT id FROM AddCustomer WHERE TRIM(IFNULL(Name,'')) = @n COLLATE NOCASE LIMIT 1";
                    find.Parameters.AddWithValue("@n", "NK");
                    object o = find.ExecuteScalar();
                    if (o != null && o != DBNull.Value) nkId = Convert.ToInt64(o);
                }
                using (var find = connection.CreateCommand())
                {
                    find.CommandText =
                        "SELECT id FROM AddCustomer WHERE TRIM(IFNULL(Name,'')) = @n COLLATE NOCASE LIMIT 1";
                    find.Parameters.AddWithValue("@n", "AZ");
                    object o = find.ExecuteScalar();
                    if (o != null && o != DBNull.Value) azId = Convert.ToInt64(o);
                }
                if (nkId <= 0 || azId <= 0 || nkId == azId) return;

                // AZ pe kitni rows?
                using (var cnt = connection.CreateCommand())
                {
                    cnt.CommandText = "SELECT COUNT(1) FROM PetrolAdd WHERE CustomerId=@az";
                    cnt.Parameters.AddWithValue("@az", azId);
                    object co = cnt.ExecuteScalar();
                    if (co == null || Convert.ToInt64(co) <= 0) return;
                }

                bool hasInParty = TableExists(connection, "RateFixInParty");
                bool hasAzAttach = TableExists(connection, "DailyDieselAzAttach");

                // AZ rows: date → target CustomerId (unique mix In same day)
                var azRows = new List<Tuple<long, string>>();
                using (var list = connection.CreateCommand())
                {
                    list.CommandText =
                        "SELECT pid, date(Date) FROM PetrolAdd WHERE CustomerId=@az";
                    list.Parameters.AddWithValue("@az", azId);
                    using (var r = list.ExecuteReader())
                    {
                        while (r.Read())
                            azRows.Add(Tuple.Create(Convert.ToInt64(r[0]), Convert.ToString(r[1]) ?? ""));
                    }
                }

                foreach (var row in azRows)
                {
                    long pid = row.Item1;
                    string day = row.Item2;
                    long targetId = nkId;

                    if ((hasInParty || hasAzAttach) && !string.IsNullOrEmpty(day))
                    {
                        var candidates = new HashSet<long>();
                        using (var find = connection.CreateCommand())
                        {
                            string mixSql;
                            if (hasInParty && hasAzAttach)
                            {
                                mixSql =
                                    @"(EXISTS (SELECT 1 FROM RateFixInParty rp
                                                 WHERE IFNULL(rp.IsActive,1)=1
                                                   AND rp.Name = TRIM(IFNULL(c.Name,'')) COLLATE NOCASE)
                                         OR EXISTS (SELECT 1 FROM DailyDieselAzAttach az
                                                 WHERE IFNULL(az.IsActive,1)=1
                                                   AND az.Name = TRIM(IFNULL(c.Name,'')) COLLATE NOCASE))";
                            }
                            else if (hasInParty)
                            {
                                mixSql =
                                    @"EXISTS (SELECT 1 FROM RateFixInParty rp
                                                WHERE IFNULL(rp.IsActive,1)=1
                                                  AND rp.Name = TRIM(IFNULL(c.Name,'')) COLLATE NOCASE)";
                            }
                            else
                            {
                                mixSql =
                                    @"EXISTS (SELECT 1 FROM DailyDieselAzAttach az
                                                WHERE IFNULL(az.IsActive,1)=1
                                                  AND az.Name = TRIM(IFNULL(c.Name,'')) COLLATE NOCASE)";
                            }

                            find.CommandText =
                                @"SELECT DISTINCT pin.CustomerId
                                  FROM PetrolAdd pin
                                  INNER JOIN AddCustomer c ON c.id = pin.CustomerId
                                  WHERE date(pin.Date) = date(@day)
                                    AND pin.CustomerId <> @az
                                    AND UPPER(TRIM(IFNULL(NULLIF(TRIM(IFNULL(pin.SaleInOut,'')),''),'In'))) = 'IN'
                                    AND " + mixSql;
                            find.Parameters.AddWithValue("@day", day);
                            find.Parameters.AddWithValue("@az", azId);
                            using (var r = find.ExecuteReader())
                            {
                                while (r.Read())
                                    candidates.Add(Convert.ToInt64(r[0]));
                            }
                        }
                        if (candidates.Count == 1)
                        {
                            foreach (long c in candidates) targetId = c;
                        }
                    }

                    using (var upd = connection.CreateCommand())
                    {
                        upd.CommandText = "UPDATE PetrolAdd SET CustomerId=@t WHERE pid=@pid AND CustomerId=@az";
                        upd.Parameters.AddWithValue("@t", targetId);
                        upd.Parameters.AddWithValue("@pid", pid);
                        upd.Parameters.AddWithValue("@az", azId);
                        upd.ExecuteNonQuery();
                    }
                }
            }
            catch { }
        }

        private static void EnsureTable(SQLiteConnection connection, string tableName, string createSql)
        {
            using (SQLiteCommand check = new SQLiteCommand(
                "SELECT name FROM sqlite_master WHERE type='table' AND name=@name", connection))
            {
                check.Parameters.AddWithValue("@name", tableName);
                object found = check.ExecuteScalar();
                if (found != null && found != DBNull.Value)
                    return;
            }

            using (SQLiteCommand create = new SQLiteCommand(createSql, connection))
                create.ExecuteNonQuery();
        }

        public static void EnsureColumn(SQLiteConnection connection, string tableName, string columnName, string columnType)
        {
            if (!TableExists(connection, tableName))
                return;

            using (SQLiteCommand cmd = new SQLiteCommand($"PRAGMA table_info({tableName})", connection))
            using (SQLiteDataReader reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (string.Equals(reader["name"].ToString(), columnName, StringComparison.OrdinalIgnoreCase))
                        return;
                }
            }

            using (SQLiteCommand alter = new SQLiteCommand(
                $"ALTER TABLE {tableName} ADD COLUMN {columnName} {columnType}", connection))
            {
                alter.ExecuteNonQuery();
            }
        }

        private static bool TableExists(SQLiteConnection connection, string tableName)
        {
            using (SQLiteCommand cmd = new SQLiteCommand(
                "SELECT 1 FROM sqlite_master WHERE type='table' AND name=@name LIMIT 1", connection))
            {
                cmd.Parameters.AddWithValue("@name", tableName);
                return cmd.ExecuteScalar() != null;
            }
        }

        private static void SeedDefaultPermissions(SQLiteConnection connection)
        {
            using (SQLiteCommand countCmd = new SQLiteCommand("SELECT COUNT(*) FROM RolePermissions", connection))
            {
                if (Convert.ToInt32(countCmd.ExecuteScalar()) > 0)
                    return;
            }

            string[] allForms =
            {
                "frmDashBoard","frmCustomerView","frmDiselView","frmCreditAdjust",
                "frmCustomerToCustomerView","frmDieselLedger","frmDealerNameView",
                "frmStockView","frmDealertoDealerView","frmDieselLedgerView",
                "frmDealerAmountCombinedView",
                "FrmDirectDealerPaymentAmountView","frmBankAccountView","frmExpense",
                "frmBulMalView","frmStockDieselView","frmClosingformEntry","frmClosing2",
                "ReportAndBackup","changepassword","ProfitLossReportForm",
                "BalanceSheetReportForm","AuditTrailView","RoleAccessView"
            };

            string[] managerSkip = { "RoleAccessView", "changepassword" };
            string[] cashierAllow =
            {
                "frmDashBoard","frmCustomerView","frmDiselView","frmCreditAdjust","ReportAndBackup"
            };

            foreach (string form in allForms)
            {
                InsertPerm(connection, "Admin", form, 1);
                InsertPerm(connection, "Manager", form, Array.IndexOf(managerSkip, form) >= 0 ? 0 : 1);
                InsertPerm(connection, "Cashier", form, Array.IndexOf(cashierAllow, form) >= 0 ? 1 : 0);
            }
        }

        private static void EnsureBulMalPermission(SQLiteConnection connection)
        {
            // Existing DB pe bhi Admin/Manager ko Bul Mal mil jaye (sync nahi)
            InsertPerm(connection, "Admin", "frmBulMalView", 1);
            InsertPerm(connection, "Manager", "frmBulMalView", 1);
        }

        private static void EnsureDefaultStockParty(SQLiteConnection connection, string partyName)
        {
            if (string.IsNullOrWhiteSpace(partyName)) return;
            using (SQLiteCommand find = new SQLiteCommand(
                "SELECT Pid FROM StockPartyName WHERE TRIM(IFNULL(PartyName,'')) = @n COLLATE NOCASE LIMIT 1",
                connection))
            {
                find.Parameters.AddWithValue("@n", partyName.Trim());
                object found = find.ExecuteScalar();
                if (found != null && found != DBNull.Value)
                    return;
            }

            using (SQLiteCommand ins = new SQLiteCommand(
                "INSERT INTO StockPartyName (PartyName, Date) VALUES (@name, @date)", connection))
            {
                ins.Parameters.AddWithValue("@name", partyName.Trim());
                ins.Parameters.AddWithValue("@date", DateTime.Now.ToString("yyyy-MM-dd"));
                ins.ExecuteNonQuery();
            }
        }

        private static void InsertPerm(SQLiteConnection connection, string role, string formKey, int canAccess)
        {
            using (SQLiteCommand cmd = new SQLiteCommand(
                "INSERT OR IGNORE INTO RolePermissions (RoleName, FormKey, CanAccess) VALUES (@role, @form, @access)", connection))
            {
                cmd.Parameters.AddWithValue("@role", role);
                cmd.Parameters.AddWithValue("@form", formKey);
                cmd.Parameters.AddWithValue("@access", canAccess);
                cmd.ExecuteNonQuery();
            }
        }
    }
}
