using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Erp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class WarehousesToForecast : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The dated lines of every parts list become numbered versions at the end.
            migrationBuilder.Sql("""
                CREATE TEMP TABLE old_bom ON COMMIT DROP AS SELECT * FROM "BomLines";
                DELETE FROM "BomLines";
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_BomLines_Items_ParentId",
                table: "BomLines");

            migrationBuilder.DropIndex(
                name: "one_invoice_per_delivery",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Despatches_OrderId",
                table: "Despatches");

            migrationBuilder.DropIndex(
                name: "IX_BomLines_ParentId",
                table: "BomLines");

            migrationBuilder.DropColumn(
                name: "ValidFrom",
                table: "BomLines");

            migrationBuilder.DropColumn(
                name: "ValidTo",
                table: "BomLines");

            migrationBuilder.RenameColumn(
                name: "ParentId",
                table: "BomLines",
                newName: "VersionId");

            migrationBuilder.CreateSequence<int>(
                name: "count_no",
                startValue: 1001L);

            migrationBuilder.CreateSequence<int>(
                name: "request_no",
                startValue: 1001L);

            migrationBuilder.CreateSequence<int>(
                name: "subcontract_no",
                startValue: 1001L);

            migrationBuilder.CreateSequence<int>(
                name: "transfer_no",
                startValue: 1001L);

            migrationBuilder.AddColumn<decimal>(
                name: "ApprovalLimitTry",
                table: "Users",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "DespatchId",
                table: "StockMovements",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PlaceId",
                table: "StockMovements",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<decimal>(
                name: "ApprovalFromTry",
                table: "Settings",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ForecastLeadDays",
                table: "Settings",
                type: "integer",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<int>(
                name: "SupplierId",
                table: "RoutingSteps",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DeliveredQuantity",
                table: "Orders",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "SupplierId",
                table: "JobSteps",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BomVersionId",
                table: "Jobs",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "HomePlaceId",
                table: "Items",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DespatchId",
                table: "Invoices",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Quantity",
                table: "Despatches",
                type: "numeric(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "SubcontractId",
                table: "Bills",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BomVersions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    ValidFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    Note = table.Column<string>(type: "text", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BomVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BomVersions_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Forecasts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    Month = table.Column<DateOnly>(type: "date", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Forecasts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Forecasts_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PurchaseRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    CreatedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    NeededBy = table.Column<DateOnly>(type: "date", nullable: true),
                    Reason = table.Column<string>(type: "text", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    OfferId = table.Column<int>(type: "integer", nullable: true),
                    PurchaseOrderId = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PurchaseRequests_PurchaseOrders_PurchaseOrderId",
                        column: x => x.PurchaseOrderId,
                        principalTable: "PurchaseOrders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Subcontracts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "text", nullable: false),
                    JobStepId = table.Column<int>(type: "integer", nullable: false),
                    SupplierId = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "text", nullable: false),
                    RateToTry = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: false),
                    SentOn = table.Column<DateOnly>(type: "date", nullable: false),
                    DueOn = table.Column<DateOnly>(type: "date", nullable: false),
                    GoodQuantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ScrapQuantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ClosedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CancelledOn = table.Column<DateOnly>(type: "date", nullable: true),
                    Note = table.Column<string>(type: "text", nullable: false),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Subcontracts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Subcontracts_JobSteps_JobStepId",
                        column: x => x.JobStepId,
                        principalTable: "JobSteps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Subcontracts_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Warehouses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:IdentitySequenceOptions", "'100', '1', '', '', 'False', '1'")
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Code = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    NameEn = table.Column<string>(type: "text", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Warehouses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PurchaseDecision",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RequestId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    By = table.Column<string>(type: "text", nullable: false),
                    AmountTry = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Note = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseDecision", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PurchaseDecision_PurchaseRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "PurchaseRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PurchaseRequestItem",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RequestId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    For = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PurchaseRequestItem", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PurchaseRequestItem_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PurchaseRequestItem_PurchaseRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "PurchaseRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SupplierOffer",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RequestId = table.Column<int>(type: "integer", nullable: false),
                    SupplierId = table.Column<int>(type: "integer", nullable: false),
                    RouteId = table.Column<int>(type: "integer", nullable: false),
                    Currency = table.Column<string>(type: "text", nullable: false),
                    LeadTimeDays = table.Column<int>(type: "integer", nullable: false),
                    ValidUntil = table.Column<DateOnly>(type: "date", nullable: true),
                    Note = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierOffer", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierOffer_PurchaseRequests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "PurchaseRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SupplierOffer_SupplierRoute_RouteId",
                        column: x => x.RouteId,
                        principalTable: "SupplierRoute",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierOffer_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SubcontractReceipt",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SubcontractOrderId = table.Column<int>(type: "integer", nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Good = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Scrap = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ReceivedBy = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SubcontractReceipt", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SubcontractReceipt_Subcontracts_SubcontractOrderId",
                        column: x => x.SubcontractOrderId,
                        principalTable: "Subcontracts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CountSheets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Number = table.Column<string>(type: "text", nullable: false),
                    WarehouseId = table.Column<int>(type: "integer", nullable: false),
                    StartedOn = table.Column<DateOnly>(type: "date", nullable: false),
                    FinishedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CancelledOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedBy = table.Column<string>(type: "text", nullable: false),
                    FinishedBy = table.Column<string>(type: "text", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CountSheets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CountSheets_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Places",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:IdentitySequenceOptions", "'100', '1', '', '', 'False', '1'")
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    WarehouseId = table.Column<int>(type: "integer", nullable: false),
                    Code = table.Column<string>(type: "text", nullable: false),
                    Active = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Places", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Places_Warehouses_WarehouseId",
                        column: x => x.WarehouseId,
                        principalTable: "Warehouses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SupplierOfferLine",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OfferId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierOfferLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierOfferLine_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SupplierOfferLine_SupplierOffer_OfferId",
                        column: x => x.OfferId,
                        principalTable: "SupplierOffer",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CountLine",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    SheetId = table.Column<int>(type: "integer", nullable: false),
                    ItemId = table.Column<int>(type: "integer", nullable: false),
                    PlaceId = table.Column<int>(type: "integer", nullable: false),
                    LotId = table.Column<int>(type: "integer", nullable: true),
                    Expected = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Counted = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    CountedBy = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CountLine", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CountLine_CountSheets_SheetId",
                        column: x => x.SheetId,
                        principalTable: "CountSheets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CountLine_Items_ItemId",
                        column: x => x.ItemId,
                        principalTable: "Items",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CountLine_Lots_LotId",
                        column: x => x.LotId,
                        principalTable: "Lots",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CountLine_Places_PlaceId",
                        column: x => x.PlaceId,
                        principalTable: "Places",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Warehouses",
                columns: new[] { "Id", "Active", "Code", "Name", "NameEn" },
                values: new object[] { 1, true, "ANA", "Ana depo", "Main warehouse" });

            migrationBuilder.InsertData(
                table: "Places",
                columns: new[] { "Id", "Active", "Code", "WarehouseId" },
                values: new object[] { 1, true, "", 1 });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_DespatchId",
                table: "StockMovements",
                column: "DespatchId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_PlaceId",
                table: "StockMovements",
                column: "PlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_RoutingSteps_SupplierId",
                table: "RoutingSteps",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_JobSteps_SupplierId",
                table: "JobSteps",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_Jobs_BomVersionId",
                table: "Jobs",
                column: "BomVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_Items_HomePlaceId",
                table: "Items",
                column: "HomePlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_OrderId",
                table: "Invoices",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "one_invoice_per_delivery",
                table: "Invoices",
                column: "DespatchId",
                unique: true,
                filter: "\"Status\" <> 'Cancelled'");

            migrationBuilder.CreateIndex(
                name: "IX_Despatches_OrderId",
                table: "Despatches",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_BomLines_VersionId_ComponentId",
                table: "BomLines",
                columns: new[] { "VersionId", "ComponentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Bills_SubcontractId",
                table: "Bills",
                column: "SubcontractId");

            migrationBuilder.CreateIndex(
                name: "IX_BomVersions_ItemId_Number",
                table: "BomVersions",
                columns: new[] { "ItemId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CountLine_ItemId",
                table: "CountLine",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_CountLine_LotId",
                table: "CountLine",
                column: "LotId");

            migrationBuilder.CreateIndex(
                name: "IX_CountLine_PlaceId",
                table: "CountLine",
                column: "PlaceId");

            migrationBuilder.CreateIndex(
                name: "IX_CountLine_SheetId",
                table: "CountLine",
                column: "SheetId");

            migrationBuilder.CreateIndex(
                name: "IX_CountSheets_Number",
                table: "CountSheets",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "one_open_count_per_warehouse",
                table: "CountSheets",
                column: "WarehouseId",
                unique: true,
                filter: "\"FinishedOn\" IS NULL AND \"CancelledOn\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Forecasts_ItemId_Month",
                table: "Forecasts",
                columns: new[] { "ItemId", "Month" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Places_WarehouseId_Code",
                table: "Places",
                columns: new[] { "WarehouseId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseDecision_RequestId",
                table: "PurchaseDecision",
                column: "RequestId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseRequestItem_ItemId",
                table: "PurchaseRequestItem",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseRequestItem_RequestId",
                table: "PurchaseRequestItem",
                column: "RequestId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseRequests_Number",
                table: "PurchaseRequests",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseRequests_PurchaseOrderId",
                table: "PurchaseRequests",
                column: "PurchaseOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_SubcontractReceipt_SubcontractOrderId",
                table: "SubcontractReceipt",
                column: "SubcontractOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_Subcontracts_JobStepId",
                table: "Subcontracts",
                column: "JobStepId");

            migrationBuilder.CreateIndex(
                name: "IX_Subcontracts_Number",
                table: "Subcontracts",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Subcontracts_SupplierId",
                table: "Subcontracts",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierOffer_RequestId_RouteId",
                table: "SupplierOffer",
                columns: new[] { "RequestId", "RouteId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupplierOffer_RouteId",
                table: "SupplierOffer",
                column: "RouteId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierOffer_SupplierId",
                table: "SupplierOffer",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierOfferLine_ItemId",
                table: "SupplierOfferLine",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierOfferLine_OfferId",
                table: "SupplierOfferLine",
                column: "OfferId");

            migrationBuilder.CreateIndex(
                name: "IX_Warehouses_Code",
                table: "Warehouses",
                column: "Code",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Bills_Subcontracts_SubcontractId",
                table: "Bills",
                column: "SubcontractId",
                principalTable: "Subcontracts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_BomLines_BomVersions_VersionId",
                table: "BomLines",
                column: "VersionId",
                principalTable: "BomVersions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_Despatches_DespatchId",
                table: "Invoices",
                column: "DespatchId",
                principalTable: "Despatches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Items_Places_HomePlaceId",
                table: "Items",
                column: "HomePlaceId",
                principalTable: "Places",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Jobs_BomVersions_BomVersionId",
                table: "Jobs",
                column: "BomVersionId",
                principalTable: "BomVersions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_JobSteps_Suppliers_SupplierId",
                table: "JobSteps",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RoutingSteps_Suppliers_SupplierId",
                table: "RoutingSteps",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_Despatches_DespatchId",
                table: "StockMovements",
                column: "DespatchId",
                principalTable: "Despatches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_Places_PlaceId",
                table: "StockMovements",
                column: "PlaceId",
                principalTable: "Places",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                -- A version starts on every day on which something in the parts list changed.
                INSERT INTO "BomVersions" ("ItemId", "Number", "ValidFrom", "Note", "CreatedBy", "CreatedAt")
                SELECT d.item, row_number() OVER (PARTITION BY d.item ORDER BY d.day), d.day, '', '-', now()
                FROM (SELECT "ParentId" AS item, "ValidFrom" AS day FROM old_bom WHERE "ValidTo" IS NULL OR "ValidTo" > "ValidFrom"
                      UNION SELECT "ParentId", "ValidTo" FROM old_bom WHERE "ValidTo" > "ValidFrom") d
                ORDER BY d.item, d.day;
                INSERT INTO "BomLines" ("VersionId", "ComponentId", "Quantity", "ScrapPct")
                SELECT v."Id", o."ComponentId", o."Quantity", o."ScrapPct" FROM "BomVersions" v
                JOIN old_bom o ON o."ParentId" = v."ItemId" AND o."ValidFrom" <= v."ValidFrom" AND (o."ValidTo" IS NULL OR o."ValidTo" > v."ValidFrom")
                ORDER BY v."Id", o."Id";
                UPDATE "Jobs" j SET "BomVersionId" = COALESCE(
                    (SELECT v."Id" FROM "BomVersions" v WHERE v."ItemId" = j."ItemId" AND v."ValidFrom" <= j."PlannedStart" ORDER BY v."ValidFrom" DESC LIMIT 1),
                    (SELECT v."Id" FROM "BomVersions" v WHERE v."ItemId" = j."ItemId" ORDER BY v."ValidFrom" LIMIT 1));

                UPDATE "Orders" SET "DeliveredQuantity" = "Quantity" WHERE "DeliveredOn" IS NOT NULL;
                UPDATE "Despatches" d SET "Quantity" = o."Quantity" FROM "Orders" o WHERE o."Id" = d."OrderId";
                UPDATE "Invoices" i SET "DespatchId" = d."Id" FROM "Despatches" d
                WHERE d."OrderId" = i."OrderId" AND d."Status" <> 'Cancelled' AND i."CancellationId" IS NULL AND i."Status" NOT IN ('Cancelled', 'Rejected');

                CREATE OR REPLACE FUNCTION protect_document() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'DELETE' OR (NEW."Number", NEW."Uuid", NEW."OrderId", NEW."Xml", NEW."IssuedAt", to_jsonb(NEW) -> 'Quantity', to_jsonb(NEW) -> 'DespatchId')
                        IS DISTINCT FROM (OLD."Number", OLD."Uuid", OLD."OrderId", OLD."Xml", OLD."IssuedAt", to_jsonb(OLD) -> 'Quantity', to_jsonb(OLD) -> 'DespatchId')
                    THEN RAISE EXCEPTION 'Issued documents are never changed or deleted'; END IF;
                    RETURN NEW;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Restore a backup instead: shelves, versions, partial deliveries and purchase requests would be lost.");
        }
    }
}
