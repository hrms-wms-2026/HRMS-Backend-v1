using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ONEVO.Infrastructure.Migrations
{
    /// <summary>
    /// Removes the foreign key (and its index) from inbox_decision_journal.actor_employee_id. SLA-sweep escalations
    /// store Guid.Empty as the actor (InboxEscalationRecorder), so a key to employees rejects every one of them, and on
    /// a database that already holds them it makes 20261125053716 (task 39e) fail outright with 50039.
    /// 39e no longer creates the key; this migration removes it from databases where the earlier version of 39e
    /// already ran. Both statements are guarded, so it is a no-op everywhere else.
    /// </summary>
    public partial class DropInboxJournalActorForeignKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                IF OBJECT_ID(N'dbo.fk_inbox_decision_journal_employees_actor_employee_id', N'F') IS NOT NULL
                    ALTER TABLE dbo.inbox_decision_journal DROP CONSTRAINT fk_inbox_decision_journal_employees_actor_employee_id;
                """);

            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM sys.indexes
                           WHERE name = N'ix_inbox_decision_journal_actor_employee_id'
                             AND object_id = OBJECT_ID(N'dbo.inbox_decision_journal'))
                    DROP INDEX ix_inbox_decision_journal_actor_employee_id ON dbo.inbox_decision_journal;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to restore: 39e no longer creates the key or the index, and re-adding the key would
            // reject the SLA-sweep escalations that use Guid.Empty as the actor.
        }
    }
}
