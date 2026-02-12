using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Aviato.Migrations
{
    /// <inheritdoc />
    public partial class AddNotesSong : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SongRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    SongName = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    Artists = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    SpotifyUrl = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    RetrievedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    UserNotes = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SongRecords", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SongRecords");
        }
    }
}
