using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class ClassroomCameraApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "GuardianAccessApprovedAtUtc",
                table: "camera_requests",
                type: "datetime(6)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "GuardianAccessApprovedAtUtc",
                table: "camera_requests");
        }
    }
}
