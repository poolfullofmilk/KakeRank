using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KakeRank.Data.Migrations;

public partial class Attempts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Attempts",
            schema: "kakerank",
            columns: table => new
            {
                Id = table
                    .Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                RollId = table.Column<long>(type: "bigint", nullable: false),
                Player = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                Milliseconds = table.Column<int>(type: "int", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Attempts", x => x.Id);
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_Attempts_RollId_Player",
            schema: "kakerank",
            table: "Attempts",
            columns: ["RollId", "Player"],
            unique: true
        );

        // The Owner's Locked Account Counts As Their New One
        migrationBuilder.Sql(
            "UPDATE kakerank.Rolls SET RolledBy = 'o38tu' WHERE RolledBy = '038tu'"
        );
        migrationBuilder.Sql(
            "UPDATE kakerank.Rolls SET ClaimedBy = 'o38tu' WHERE ClaimedBy = '038tu'"
        );
        migrationBuilder.Sql("UPDATE kakerank.Gains SET Player = 'o38tu' WHERE Player = '038tu'");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "Attempts", schema: "kakerank");
    }
}
