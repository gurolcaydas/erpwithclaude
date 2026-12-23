using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Erp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Accounting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "BooksClosedUntil",
                table: "Settings",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "BooksStart",
                table: "Settings",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AccountId",
                table: "Bills",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "JournalEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "text", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    DocumentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Source = table.Column<string>(type: "text", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false),
                    ReversesId = table.Column<int>(type: "integer", nullable: true),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JournalEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JournalEntries_JournalEntries_ReversesId",
                        column: x => x.ReversesId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LedgerAccounts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:IdentitySequenceOptions", "'1000', '1', '', '', 'False', '1'")
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Code = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    NameEn = table.Column<string>(type: "text", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LedgerAccounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "JournalLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    EntryId = table.Column<int>(type: "integer", nullable: false),
                    AccountId = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "text", nullable: false),
                    CurrencyAmount = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    CustomerId = table.Column<int>(type: "integer", nullable: true),
                    SupplierId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JournalLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JournalLines_Customers_CustomerId",
                        column: x => x.CustomerId,
                        principalTable: "Customers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JournalLines_JournalEntries_EntryId",
                        column: x => x.EntryId,
                        principalTable: "JournalEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JournalLines_LedgerAccounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "LedgerAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_JournalLines_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "LedgerAccounts",
                columns: new[] { "Id", "Active", "Code", "Name", "NameEn" },
                values: new object[,]
                {
                    { 100, true, "100", "Kasa", "Cash" },
                    { 101, true, "101", "Alınan Çekler", "Cheques received" },
                    { 102, true, "102", "Bankalar", "Banks" },
                    { 103, true, "103", "Verilen Çekler ve Ödeme Emirleri (-)", "Cheques given and payment orders (-)" },
                    { 108, true, "108", "Diğer Hazır Değerler", "Other liquid assets" },
                    { 120, true, "120", "Alıcılar", "Customers" },
                    { 121, true, "121", "Alacak Senetleri", "Notes receivable" },
                    { 126, true, "126", "Verilen Depozito ve Teminatlar", "Deposits given" },
                    { 128, true, "128", "Şüpheli Ticari Alacaklar", "Doubtful trade receivables" },
                    { 129, true, "129", "Şüpheli Ticari Alacaklar Karşılığı (-)", "Provision for doubtful receivables (-)" },
                    { 131, true, "131", "Ortaklardan Alacaklar", "Due from shareholders" },
                    { 136, true, "136", "Diğer Çeşitli Alacaklar", "Other receivables" },
                    { 150, true, "150", "İlk Madde ve Malzeme", "Raw materials" },
                    { 151, true, "151", "Yarı Mamuller - Üretim", "Work in progress" },
                    { 152, true, "152", "Mamuller", "Finished goods" },
                    { 153, true, "153", "Ticari Mallar", "Merchandise" },
                    { 157, true, "157", "Diğer Stoklar", "Other stock" },
                    { 159, true, "159", "Verilen Sipariş Avansları", "Advances given to suppliers" },
                    { 180, true, "180", "Gelecek Aylara Ait Giderler", "Prepaid expenses" },
                    { 190, true, "190", "Devreden KDV", "VAT carried forward" },
                    { 191, true, "191", "İndirilecek KDV", "Deductible VAT" },
                    { 193, true, "193", "Peşin Ödenen Vergiler ve Fonlar", "Prepaid taxes" },
                    { 195, true, "195", "İş Avansları", "Work advances" },
                    { 196, true, "196", "Personel Avansları", "Employee advances" },
                    { 197, true, "197", "Sayım ve Tesellüm Noksanları", "Count shortages" },
                    { 250, true, "250", "Arazi ve Arsalar", "Land" },
                    { 252, true, "252", "Binalar", "Buildings" },
                    { 253, true, "253", "Tesis, Makine ve Cihazlar", "Plant and machinery" },
                    { 254, true, "254", "Taşıtlar", "Vehicles" },
                    { 255, true, "255", "Demirbaşlar", "Furniture and fixtures" },
                    { 257, true, "257", "Birikmiş Amortismanlar (-)", "Accumulated depreciation (-)" },
                    { 260, true, "260", "Haklar", "Rights" },
                    { 268, true, "268", "Birikmiş Amortismanlar (-)", "Accumulated amortisation (-)" },
                    { 280, true, "280", "Gelecek Yıllara Ait Giderler", "Expenses of later years" },
                    { 300, true, "300", "Banka Kredileri", "Bank loans" },
                    { 309, true, "309", "Diğer Mali Borçlar", "Other financial liabilities" },
                    { 320, true, "320", "Satıcılar", "Suppliers" },
                    { 321, true, "321", "Borç Senetleri", "Notes payable" },
                    { 326, true, "326", "Alınan Depozito ve Teminatlar", "Deposits received" },
                    { 331, true, "331", "Ortaklara Borçlar", "Due to shareholders" },
                    { 335, true, "335", "Personele Borçlar", "Due to employees" },
                    { 336, true, "336", "Diğer Çeşitli Borçlar", "Other payables" },
                    { 340, true, "340", "Alınan Sipariş Avansları", "Advances received from customers" },
                    { 360, true, "360", "Ödenecek Vergi ve Fonlar", "Taxes payable" },
                    { 361, true, "361", "Ödenecek Sosyal Güvenlik Kesintileri", "Social security payable" },
                    { 368, true, "368", "Vadesi Geçmiş Ertelenmiş veya Taksitlendirilmiş Vergi ve Diğer Yükümlülükler", "Overdue or deferred taxes" },
                    { 370, true, "370", "Dönem Kârı Vergi ve Diğer Yasal Yükümlülük Karşılıkları", "Provision for tax on profit" },
                    { 371, true, "371", "Dönem Kârının Peşin Ödenen Vergi ve Diğer Yükümlülükleri (-)", "Prepaid tax on profit (-)" },
                    { 372, true, "372", "Kıdem Tazminatı Karşılığı", "Provision for severance pay" },
                    { 380, true, "380", "Gelecek Aylara Ait Gelirler", "Deferred income" },
                    { 391, true, "391", "Hesaplanan KDV", "VAT charged" },
                    { 397, true, "397", "Sayım ve Tesellüm Fazlaları", "Count surpluses" },
                    { 400, true, "400", "Banka Kredileri (uzun vadeli)", "Bank loans (long term)" },
                    { 472, true, "472", "Kıdem Tazminatı Karşılığı (uzun vadeli)", "Provision for severance pay (long term)" },
                    { 500, true, "500", "Sermaye", "Capital" },
                    { 501, true, "501", "Ödenmemiş Sermaye (-)", "Unpaid capital (-)" },
                    { 540, true, "540", "Yasal Yedekler", "Legal reserves" },
                    { 570, true, "570", "Geçmiş Yıllar Kârları", "Profits of earlier years" },
                    { 580, true, "580", "Geçmiş Yıllar Zararları (-)", "Losses of earlier years (-)" },
                    { 590, true, "590", "Dönem Net Kârı", "Net profit of the year" },
                    { 591, true, "591", "Dönem Net Zararı (-)", "Net loss of the year (-)" },
                    { 600, true, "600", "Yurt İçi Satışlar", "Domestic sales" },
                    { 601, true, "601", "Yurt Dışı Satışlar", "Export sales" },
                    { 602, true, "602", "Diğer Gelirler", "Other revenue" },
                    { 610, true, "610", "Satıştan İadeler (-)", "Sales returns (-)" },
                    { 611, true, "611", "Satış İskontoları (-)", "Sales discounts (-)" },
                    { 612, true, "612", "Diğer İndirimler (-)", "Other deductions (-)" },
                    { 620, true, "620", "Satılan Mamuller Maliyeti (-)", "Cost of products sold (-)" },
                    { 621, true, "621", "Satılan Ticari Mallar Maliyeti (-)", "Cost of merchandise sold (-)" },
                    { 622, true, "622", "Satılan Hizmet Maliyeti (-)", "Cost of services sold (-)" },
                    { 623, true, "623", "Diğer Satışların Maliyeti (-)", "Cost of other sales (-)" },
                    { 630, true, "630", "Araştırma ve Geliştirme Giderleri (-)", "Research and development (-)" },
                    { 631, true, "631", "Pazarlama, Satış ve Dağıtım Giderleri (-)", "Marketing, sales and distribution (-)" },
                    { 632, true, "632", "Genel Yönetim Giderleri (-)", "General administration (-)" },
                    { 642, true, "642", "Faiz Gelirleri", "Interest income" },
                    { 646, true, "646", "Kambiyo Kârları", "Exchange gains" },
                    { 649, true, "649", "Diğer Olağan Gelir ve Kârlar", "Other ordinary income" },
                    { 654, true, "654", "Karşılık Giderleri (-)", "Provision expenses (-)" },
                    { 656, true, "656", "Kambiyo Zararları (-)", "Exchange losses (-)" },
                    { 659, true, "659", "Diğer Olağan Gider ve Zararlar (-)", "Other ordinary expenses (-)" },
                    { 660, true, "660", "Kısa Vadeli Borçlanma Giderleri (-)", "Short-term borrowing costs (-)" },
                    { 661, true, "661", "Uzun Vadeli Borçlanma Giderleri (-)", "Long-term borrowing costs (-)" },
                    { 679, true, "679", "Diğer Olağandışı Gelir ve Kârlar", "Other extraordinary income" },
                    { 689, true, "689", "Diğer Olağandışı Gider ve Zararlar (-)", "Other extraordinary expenses (-)" },
                    { 690, true, "690", "Dönem Kârı veya Zararı", "Profit or loss of the year" },
                    { 691, true, "691", "Dönem Kârı Vergi ve Diğer Yasal Yükümlülük Karşılıkları (-)", "Tax on profit (-)" },
                    { 692, true, "692", "Dönem Net Kârı veya Zararı", "Net profit or loss of the year" },
                    { 710, true, "710", "Direkt İlk Madde ve Malzeme Giderleri", "Direct materials" },
                    { 711, true, "711", "Direkt İlk Madde ve Malzeme Yansıtma", "Direct materials reflected" },
                    { 720, true, "720", "Direkt İşçilik Giderleri", "Direct labour" },
                    { 721, true, "721", "Direkt İşçilik Giderleri Yansıtma", "Direct labour reflected" },
                    { 730, true, "730", "Genel Üretim Giderleri", "Production overhead" },
                    { 731, true, "731", "Genel Üretim Giderleri Yansıtma", "Production overhead reflected" },
                    { 740, true, "740", "Hizmet Üretim Maliyeti", "Cost of services" },
                    { 741, true, "741", "Hizmet Üretim Maliyeti Yansıtma", "Cost of services reflected" },
                    { 750, true, "750", "Araştırma ve Geliştirme Giderleri", "Research and development" },
                    { 751, true, "751", "Araştırma ve Geliştirme Giderleri Yansıtma", "Research and development reflected" },
                    { 760, true, "760", "Pazarlama, Satış ve Dağıtım Giderleri", "Marketing, sales and distribution" },
                    { 761, true, "761", "Pazarlama, Satış ve Dağıtım Giderleri Yansıtma", "Marketing, sales and distribution reflected" },
                    { 770, true, "770", "Genel Yönetim Giderleri", "General administration" },
                    { 771, true, "771", "Genel Yönetim Giderleri Yansıtma", "General administration reflected" },
                    { 780, true, "780", "Finansman Giderleri", "Financing expenses" },
                    { 781, true, "781", "Finansman Giderleri Yansıtma", "Financing expenses reflected" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Bills_AccountId",
                table: "Bills",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntries_Number",
                table: "JournalEntries",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntries_ReversesId",
                table: "JournalEntries",
                column: "ReversesId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntries_Source",
                table: "JournalEntries",
                column: "Source");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_AccountId",
                table: "JournalLines",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_CustomerId",
                table: "JournalLines",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_EntryId",
                table: "JournalLines",
                column: "EntryId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_SupplierId",
                table: "JournalLines",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_LedgerAccounts_Code",
                table: "LedgerAccounts",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Bills_LedgerAccounts_AccountId",
                table: "Bills",
                column: "AccountId",
                principalTable: "LedgerAccounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                CREATE TRIGGER entries_are_append_only BEFORE UPDATE OR DELETE ON "JournalEntries" FOR EACH ROW EXECUTE FUNCTION refuse_change();
                CREATE TRIGGER entry_lines_are_append_only BEFORE UPDATE OR DELETE ON "JournalLines" FOR EACH ROW EXECUTE FUNCTION refuse_change();
                CREATE FUNCTION check_entry_balance() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF (SELECT sum("Amount") FROM "JournalLines" WHERE "EntryId" = NEW."EntryId") <> 0 THEN RAISE EXCEPTION 'Journal entry % does not balance', NEW."EntryId"; END IF;
                    RETURN NULL;
                END $$;
                CREATE CONSTRAINT TRIGGER entry_balances AFTER INSERT ON "JournalLines" DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_entry_balance();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER entry_balances ON \"JournalLines\"; DROP FUNCTION check_entry_balance();");
            migrationBuilder.DropForeignKey(
                name: "FK_Bills_LedgerAccounts_AccountId",
                table: "Bills");

            migrationBuilder.DropTable(
                name: "JournalLines");

            migrationBuilder.DropTable(
                name: "JournalEntries");

            migrationBuilder.DropTable(
                name: "LedgerAccounts");

            migrationBuilder.DropIndex(
                name: "IX_Bills_AccountId",
                table: "Bills");

            migrationBuilder.DropColumn(
                name: "BooksClosedUntil",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "BooksStart",
                table: "Settings");

            migrationBuilder.DropColumn(
                name: "AccountId",
                table: "Bills");
        }
    }
}
