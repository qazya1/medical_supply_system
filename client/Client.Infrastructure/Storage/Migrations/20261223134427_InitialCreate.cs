using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Client.Infrastructure.Storage.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DeviceEvents",
                columns: table => new
                {
                    EventId = table.Column<long>(type: "INTEGER", nullable: false),
                    EventType = table.Column<string>(type: "TEXT", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ScheduleId = table.Column<long>(type: "INTEGER", nullable: true),
                    DeviceMode = table.Column<string>(type: "TEXT", nullable: false),
                    CellId = table.Column<int>(type: "INTEGER", nullable: true),
                    ErrorCode = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeviceEvents", x => x.EventId);
                    table.CheckConstraint("CK_DeviceEvents_DeviceMode", "DeviceMode IN ('IDLE', 'EXECUTION', 'LOADING', 'AWAITING_LOADING')");
                    table.CheckConstraint("CK_DeviceEvents_EventType", "EventType IN ('CELL_UNLOCKED', 'CELL_OPENED', 'CELL_CLOSED', 'CELL_LOCKED', 'INTAKE_DUE', 'LOADING_REQUIRED', 'DEVICE_ERROR')");
                });

            migrationBuilder.CreateTable(
                name: "DeviceSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    CellCount = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeviceSettings", x => x.Id);
                    table.CheckConstraint("CK_DeviceSettings_CellCount", "CellCount IS NULL OR CellCount > 0");
                    table.CheckConstraint("CK_DeviceSettings_Id", "Id = 1");
                });

            migrationBuilder.CreateTable(
                name: "Schedules",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Status = table.Column<string>(type: "TEXT", nullable: false),
                    ClosedAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Schedules", x => x.Id);
                    table.CheckConstraint("CK_Schedules_Status", "Status IN ('Draft', 'Active', 'Finished', 'Replaced')");
                });

            migrationBuilder.CreateTable(
                name: "ScheduleTemplates",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScheduleTemplates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Session",
                columns: table => new
                {
                    SettingsId = table.Column<int>(type: "INTEGER", nullable: false),
                    Login = table.Column<string>(type: "TEXT", nullable: false),
                    ProtectedToken = table.Column<byte[]>(type: "BLOB", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Session", x => x.SettingsId);
                    table.CheckConstraint("CK_Session_SettingsId", "SettingsId = 1");
                    table.ForeignKey(
                        name: "FK_Session_DeviceSettings_SettingsId",
                        column: x => x.SettingsId,
                        principalTable: "DeviceSettings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ScheduleEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ScheduleId = table.Column<long>(type: "INTEGER", nullable: false),
                    AppointmentTime = table.Column<DateTime>(type: "TEXT", nullable: false),
                    CellId = table.Column<int>(type: "INTEGER", nullable: true),
                    ActualStatus = table.Column<string>(type: "TEXT", nullable: false),
                    LoadingConfirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScheduleEntries", x => x.Id);
                    table.CheckConstraint("CK_ScheduleEntries_ActualStatus", "ActualStatus IN ('Unknown', 'Taken', 'NotTaken', 'Cancelled')");
                    table.ForeignKey(
                        name: "FK_ScheduleEntries_Schedules_ScheduleId",
                        column: x => x.ScheduleId,
                        principalTable: "Schedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TemplateEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TemplateId = table.Column<long>(type: "INTEGER", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false),
                    DayOffset = table.Column<int>(type: "INTEGER", nullable: false),
                    Time = table.Column<TimeOnly>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TemplateEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TemplateEntries_ScheduleTemplates_TemplateId",
                        column: x => x.TemplateId,
                        principalTable: "ScheduleTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ScheduleDoses",
                columns: table => new
                {
                    EntryId = table.Column<long>(type: "INTEGER", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    TabletCount = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScheduleDoses", x => new { x.EntryId, x.Position });
                    table.CheckConstraint("CK_ScheduleDoses_TabletCount", "TabletCount > 0");
                    table.ForeignKey(
                        name: "FK_ScheduleDoses_ScheduleEntries_EntryId",
                        column: x => x.EntryId,
                        principalTable: "ScheduleEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TemplateDoses",
                columns: table => new
                {
                    TemplateEntryId = table.Column<long>(type: "INTEGER", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    TabletCount = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TemplateDoses", x => new { x.TemplateEntryId, x.Position });
                    table.CheckConstraint("CK_TemplateDoses_TabletCount", "TabletCount > 0");
                    table.ForeignKey(
                        name: "FK_TemplateDoses_TemplateEntries_TemplateEntryId",
                        column: x => x.TemplateEntryId,
                        principalTable: "TemplateEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeviceEvents_ScheduleId_CellId_OccurredAt",
                table: "DeviceEvents",
                columns: new[] { "ScheduleId", "CellId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleEntries_ScheduleId_CellId",
                table: "ScheduleEntries",
                columns: new[] { "ScheduleId", "CellId" },
                unique: true,
                filter: "CellId IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ScheduleEntries_ScheduleId_Position",
                table: "ScheduleEntries",
                columns: new[] { "ScheduleId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_Schedules_Active",
                table: "Schedules",
                column: "Status",
                unique: true,
                filter: "Status = 'Active'");

            migrationBuilder.CreateIndex(
                name: "UX_Schedules_Draft",
                table: "Schedules",
                column: "Status",
                unique: true,
                filter: "Status = 'Draft'");

            migrationBuilder.CreateIndex(
                name: "IX_TemplateEntries_TemplateId_Position",
                table: "TemplateEntries",
                columns: new[] { "TemplateId", "Position" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DeviceEvents");

            migrationBuilder.DropTable(
                name: "ScheduleDoses");

            migrationBuilder.DropTable(
                name: "Session");

            migrationBuilder.DropTable(
                name: "TemplateDoses");

            migrationBuilder.DropTable(
                name: "ScheduleEntries");

            migrationBuilder.DropTable(
                name: "DeviceSettings");

            migrationBuilder.DropTable(
                name: "TemplateEntries");

            migrationBuilder.DropTable(
                name: "Schedules");

            migrationBuilder.DropTable(
                name: "ScheduleTemplates");
        }
    }
}
