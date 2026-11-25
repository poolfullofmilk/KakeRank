using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace KakeRank.Data.Migrations;

public partial class Initial : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(name: "kakerank");

        migrationBuilder.CreateTable(
            name: "Gains",
            schema: "kakerank",
            columns: table => new
            {
                Id = table
                    .Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                MessageId = table.Column<long>(type: "bigint", nullable: false),
                Line = table.Column<int>(type: "int", nullable: false),
                Player = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                Amount = table.Column<int>(type: "int", nullable: false),
                GainedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Gains", x => x.Id);
            }
        );

        migrationBuilder.CreateTable(
            name: "Rolls",
            schema: "kakerank",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Kakera = table.Column<int>(type: "int", nullable: false),
                RolledBy = table.Column<string>(
                    type: "nvarchar(64)",
                    maxLength: 64,
                    nullable: false
                ),
                RolledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                ClaimedBy = table.Column<string>(
                    type: "nvarchar(64)",
                    maxLength: 64,
                    nullable: true
                ),
                ClaimMilliseconds = table.Column<int>(type: "int", nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Rolls", x => x.Id);
            }
        );

        migrationBuilder.CreateIndex(
            name: "IX_Gains_GainedAt",
            schema: "kakerank",
            table: "Gains",
            column: "GainedAt"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Gains_MessageId_Line",
            schema: "kakerank",
            table: "Gains",
            columns: ["MessageId", "Line"],
            unique: true
        );

        migrationBuilder.CreateIndex(
            name: "IX_Rolls_Name",
            schema: "kakerank",
            table: "Rolls",
            column: "Name"
        );

        migrationBuilder.CreateIndex(
            name: "IX_Rolls_RolledAt",
            schema: "kakerank",
            table: "Rolls",
            column: "RolledAt"
        );
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "Gains", schema: "kakerank");

        migrationBuilder.DropTable(name: "Rolls", schema: "kakerank");
    }
}
