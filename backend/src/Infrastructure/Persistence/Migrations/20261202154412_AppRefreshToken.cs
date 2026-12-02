using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AnaliseDocumentos.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AppRefreshToken : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PreviousRefreshTokenHash",
                schema: "app",
                table: "UserSessions",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RefreshTokenHash",
                schema: "app",
                table: "UserSessions",
                type: "varchar(64)",
                unicode: false,
                maxLength: 64,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PreviousRefreshTokenHash",
                schema: "app",
                table: "UserSessions");

            migrationBuilder.DropColumn(
                name: "RefreshTokenHash",
                schema: "app",
                table: "UserSessions");
        }
    }
}
