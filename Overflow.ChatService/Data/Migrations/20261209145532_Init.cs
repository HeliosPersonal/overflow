using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

#nullable disable

namespace Overflow.ChatService.Data.Migrations;

/// <inheritdoc />
public partial class _20261209145532_Init : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Topics",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Title = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                TitleSource = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                IsPinned = table.Column<bool>(type: "boolean", nullable: false),
                PinnedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DefaultModelId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                SearchVector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: false)
                    .Annotation("Npgsql:TsVectorConfig", "simple")
                    .Annotation("Npgsql:TsVectorProperties", new[] { "Title" })
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Topics", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Messages",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TopicId = table.Column<Guid>(type: "uuid", nullable: false),
                Role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                Content = table.Column<string>(type: "text", nullable: false),
                ModelId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                PromptTokens = table.Column<int>(type: "integer", nullable: true),
                CompletionTokens = table.Column<int>(type: "integer", nullable: true),
                TokensEstimated = table.Column<bool>(type: "boolean", nullable: false),
                LatencyMs = table.Column<int>(type: "integer", nullable: true),
                TtftMs = table.Column<int>(type: "integer", nullable: true),
                Rating = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                ParentMessageId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                SearchVector = table.Column<NpgsqlTsVector>(type: "tsvector", nullable: false)
                    .Annotation("Npgsql:TsVectorConfig", "simple")
                    .Annotation("Npgsql:TsVectorProperties", new[] { "Content" })
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Messages", x => x.Id);
                table.ForeignKey(
                    name: "FK_Messages_Topics_TopicId",
                    column: x => x.TopicId,
                    principalTable: "Topics",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Messages_SearchVector",
            table: "Messages",
            column: "SearchVector")
            .Annotation("Npgsql:IndexMethod", "GIN");

        migrationBuilder.CreateIndex(
            name: "IX_Messages_TopicId_CreatedAt",
            table: "Messages",
            columns: new[] { "TopicId", "CreatedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_Topics_SearchVector",
            table: "Topics",
            column: "SearchVector")
            .Annotation("Npgsql:IndexMethod", "GIN");

        migrationBuilder.CreateIndex(
            name: "IX_Topics_UserId_IsPinned_PinnedAt_UpdatedAt",
            table: "Topics",
            columns: new[] { "UserId", "IsPinned", "PinnedAt", "UpdatedAt" },
            descending: new[] { false, true, true, true });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Messages");

        migrationBuilder.DropTable(
            name: "Topics");
    }
}
