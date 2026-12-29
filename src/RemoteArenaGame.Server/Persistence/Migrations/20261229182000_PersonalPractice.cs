using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RemoteArenaGame.Server.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PersonalPractice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(name: "PracticeLevel", table: "Rooms", type: "INTEGER", nullable: true);
            migrationBuilder.AddColumn<string>(name: "PracticeResultJson", table: "Rooms", type: "TEXT", nullable: true);
            migrationBuilder.AddColumn<int>(name: "PracticeLevel", table: "Matches", type: "INTEGER", nullable: true);
            migrationBuilder.CreateIndex(
                name: "IX_Rooms_HostStudentId",
                table: "Rooms",
                column: "HostStudentId",
                unique: true,
                filter: "PracticeLevel IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_Rooms_HostStudentId", table: "Rooms");
            migrationBuilder.DropColumn(name: "PracticeLevel", table: "Matches");
            migrationBuilder.DropColumn(name: "PracticeResultJson", table: "Rooms");
            migrationBuilder.DropColumn(name: "PracticeLevel", table: "Rooms");
        }
    }
}
