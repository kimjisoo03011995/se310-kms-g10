using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Kms.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class OnsiteEnrollmentBeforeGuardian : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<long>(
                name: "GuardianUserId",
                table: "enrollment_applications",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<long>(
                name: "GuardianUserId",
                table: "enrollment_applications",
                type: "bigint",
                nullable: false,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
        }
    }
}
