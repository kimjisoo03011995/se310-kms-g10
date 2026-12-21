using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace Kms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddJournalWebPush : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "journal_push_devices",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    EndpointDigest = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Endpoint = table.Column<string>(type: "varchar(2048)", maxLength: 2048, nullable: false),
                    PublicKey = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    AuthSecret = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_journal_push_devices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_journal_push_devices_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "journal_push_deliveries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    DeviceId = table.Column<long>(type: "bigint", nullable: false),
                    NotificationId = table.Column<long>(type: "bigint", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_journal_push_deliveries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_journal_push_deliveries_journal_push_devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "journal_push_devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_journal_push_deliveries_notifications_NotificationId",
                        column: x => x.NotificationId,
                        principalTable: "notifications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_journal_push_deliveries_DeviceId_NotificationId",
                table: "journal_push_deliveries",
                columns: new[] { "DeviceId", "NotificationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_journal_push_deliveries_NextAttemptAtUtc_Id",
                table: "journal_push_deliveries",
                columns: new[] { "NextAttemptAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_journal_push_deliveries_NotificationId",
                table: "journal_push_deliveries",
                column: "NotificationId");

            migrationBuilder.CreateIndex(
                name: "IX_journal_push_devices_EndpointDigest",
                table: "journal_push_devices",
                column: "EndpointDigest",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_journal_push_devices_UserId",
                table: "journal_push_devices",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "journal_push_deliveries");

            migrationBuilder.DropTable(
                name: "journal_push_devices");
        }
    }
}
