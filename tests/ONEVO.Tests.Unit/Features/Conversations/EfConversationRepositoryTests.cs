using FluentAssertions;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ONEVO.Application.Common.ServiceInterfaces;
using ONEVO.Application.Features.Conversations.Contracts;
using ONEVO.Application.Features.Conversations.Services;
using ONEVO.Domain.Features.Conversations.Entities;
using ONEVO.Domain.Features.CoreHr.Entities;
using ONEVO.Domain.Lookups;
using ONEVO.Infrastructure.Identity.CurrentUser;
using ONEVO.Infrastructure.Identity.Tenancy;
using ONEVO.Infrastructure.Persistence;
using ONEVO.Infrastructure.Persistence.Interceptors;
using ONEVO.Infrastructure.Persistence.Repositories.Conversations;
using ONEVO.Tests.Unit.Features.Auth;
using Xunit;

namespace ONEVO.Tests.Unit.Features.Conversations;

public sealed class EfConversationRepositoryTests : IDisposable
{
    private static readonly Guid TenantId = Guid.NewGuid();
    private static readonly Guid Me = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();

    private readonly string _connectionString;
    private readonly SqliteConnection _masterConnection;
    private readonly TestClock _clock = new();

    public EfConversationRepositoryTests()
    {
        _connectionString = $"Data Source=conversations_{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Foreign Keys=False";
        _masterConnection = new SqliteConnection(_connectionString);
        _masterConnection.Open();
        using var schemaContext = CreateContext();
        schemaContext.Database.EnsureCreated();
    }

    public void Dispose() => _masterConnection.Dispose();

    private static Conversation NewConversation(ItemRef subject, Guid? tenantId = null) => new()
    {
        Id = Guid.NewGuid(), TenantId = tenantId ?? TenantId, SubjectSource = subject.Source, SubjectKind = subject.Kind, SubjectId = subject.Id
    };

    private static ConversationMessage NewMessage(Guid conversationId, Guid? author, string body = "<p>x</p>") => new()
    {
        Id = Guid.NewGuid(), TenantId = TenantId, ConversationId = conversationId, AuthorEmployeeId = author,
        Kind = author is null ? ConversationMessageKinds.System : ConversationMessageKinds.Text, BodyHtml = body
    };

    private static ItemRef NewRef(string kind = "approval") => new("work", kind, Guid.NewGuid());

    [Fact]
    public async Task Reactions_are_one_per_person_per_message_listed_oldest_first_and_removable()
    {
        var conversation = NewConversation(NewRef());
        var message = NewMessage(conversation.Id, Me);
        ConversationMessageReaction Reaction(Guid employee, string emoji) => new()
        {
            Id = Guid.NewGuid(), TenantId = TenantId, MessageId = message.Id, EmployeeId = employee, Emoji = emoji
        };
        // The audit interceptor stamps CreatedAt from the clock: Me reacts first, Other a minute later.
        await using (var db = CreateContext())
        {
            var repo = new EfConversationRepository(db);
            await repo.GetOrCreateAsync(conversation);
            await repo.AddMessageAsync(message, []);
            await repo.AddReactionAsync(Reaction(Me, "👍"));
            await db.SaveChangesAsync();
            _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
            await repo.AddReactionAsync(Reaction(Other, "😂"));
            await db.SaveChangesAsync();
        }

        await using (var db = CreateContext())
        {
            var repo = new EfConversationRepository(db);
            (await repo.ListReactionsAsync(TenantId, [message.Id]))[message.Id].Select(r => r.Emoji).Should().Equal("👍", "😂");
            await repo.AddReactionAsync(Reaction(Me, "🎉"));
            var duplicate = async () => await db.SaveChangesAsync();
            await duplicate.Should().ThrowAsync<DbUpdateException>("one reaction per person per message");
        }

        await using (var db = CreateContext())
        {
            var repo = new EfConversationRepository(db);
            repo.RemoveReaction((await repo.GetReactionAsync(TenantId, message.Id, Me))!);
            await db.SaveChangesAsync();
            (await repo.ListReactionsAsync(TenantId, [message.Id]))[message.Id].Should().ContainSingle().Which.EmployeeId.Should().Be(Other);
        }
    }

    [Fact]
    public async Task CountUnreadInListedChats_matches_the_listing_rules_in_one_query()
    {
        var direct = NewConversation(new ItemRef(ConversationSources.Direct, "pair", Guid.NewGuid()));
        var group = NewConversation(new ItemRef(ConversationSources.Group, "group", Guid.NewGuid()));
        var mutedGroup = NewConversation(new ItemRef(ConversationSources.Group, "group", Guid.NewGuid()));
        var plainCase = NewConversation(NewRef());
        var caseGroup = NewConversation(NewRef());
        var leftChat = NewConversation(new ItemRef(ConversationSources.Direct, "pair", Guid.NewGuid()));
        var lastRead = _clock.UtcNow.AddMinutes(5);
        ConversationParticipant Member(Conversation c, DateTimeOffset? read = null, DateTimeOffset? left = null) => new()
        {
            Id = Guid.NewGuid(), TenantId = TenantId, ConversationId = c.Id, EmployeeId = Me,
            JoinReason = ConversationJoinReasons.Base, AddedAt = _clock.UtcNow, LastReadAt = read, LeftAt = left
        };
        var hidden = NewMessage(direct.Id, Other);
        var caseGroupEvent = NewMessage(caseGroup.Id, null);
        caseGroupEvent.SystemEventJson = ConversationUnreadCounts.CaseGroupEventPrefix + ",\"id\":\"x\"}";
        var evidence = NewMessage(direct.Id, Other);
        evidence.Kind = ConversationMessageKinds.Evidence;
        // What the inbox projector drops into a 1-on-1 chat: a case card and its "approved by ..." line. The chat list
        // shows neither as unread, so the rail badge must not either (it stayed at 9+ with every chat read).
        var caseCard = NewMessage(direct.Id, null);
        caseCard.Kind = ConversationMessageKinds.Case;
        var resolvedLine = NewMessage(direct.Id, null);

        await using (var db = CreateContext())
        {
            db.Conversations.AddRange(direct, group, mutedGroup, plainCase, caseGroup, leftChat);
            db.ConversationParticipants.AddRange(
                Member(direct, read: lastRead), Member(group), Member(mutedGroup), Member(plainCase), Member(caseGroup),
                Member(leftChat, left: _clock.UtcNow));
            db.ConversationMessages.Add(NewMessage(direct.Id, Other));   // before LastReadAt: read
            await db.SaveChangesAsync();
            _clock.UtcNow = lastRead.AddMinutes(1);
            db.ConversationMessages.AddRange(
                NewMessage(direct.Id, Other),                            // unread
                NewMessage(direct.Id, Me),                               // own
                evidence, hidden, caseCard, resolvedLine,
                NewMessage(group.Id, Other),                             // unread
                NewMessage(mutedGroup.Id, Other),                        // muted
                NewMessage(plainCase.Id, Other),                         // a case chat that is not a group is not listed
                caseGroupEvent, NewMessage(caseGroup.Id, Other),         // a case group: the event and the message
                NewMessage(leftChat.Id, Other));                         // left
            db.ConversationMessageHides.Add(new ConversationMessageHide { Id = Guid.NewGuid(), TenantId = TenantId, MessageId = hidden.Id, EmployeeId = Me });
            db.ConversationMutes.Add(new ConversationMute { Id = Guid.NewGuid(), TenantId = TenantId, ConversationId = mutedGroup.Id, EmployeeId = Me });
            await db.SaveChangesAsync();
        }

        await using var read = CreateContext();
        var repo = new EfConversationRepository(read);
        var total = await repo.CountUnreadInListedChatsAsync(TenantId, Me, ConversationUnreadCounts.CaseGroupEventPrefix);

        // The listing-based rules this aggregate replaces, over the same data.
        var members = await repo.ListMemberConversationsAsync(TenantId, Me);
        var caseIds = members.Where(m => !ConversationSources.IsPeopleChat(m.Conversation.SubjectSource)).Select(m => m.Conversation.Id).ToList();
        var groups = await repo.LatestSystemEventsAsync(TenantId, caseIds, [PeopleChatEvents.CaseGroup]);
        var muted = await repo.ListMutedConversationIdsAsync(TenantId, Me);
        var listed = members.Where(m => ConversationSources.IsPeopleChat(m.Conversation.SubjectSource) || groups.ContainsKey(m.Conversation.Id))
            .Where(m => !muted.Contains(m.Conversation.Id)).Select(m => m.Conversation.Id).ToList();
        var expected = (await repo.CountUnreadByConversationAsync(TenantId, Me, listed, textOnly: true)).Values.Sum();

        total.Should().Be(expected, "the badge counts unread exactly as the chat list rows do: text messages only");
        total.Should().Be(3, "direct 1 + group 1 + case group 1 (its message; the group event, case card and resolved line are not text)");
        (await repo.CountUnreadInListedChatsAsync(Guid.NewGuid(), Me, ConversationUnreadCounts.CaseGroupEventPrefix)).Should().Be(0);
    }

    [Fact]
    public async Task GetOrCreate_returns_the_existing_conversation_when_the_subject_already_has_one()
    {
        var subject = NewRef();
        var winner = NewConversation(subject);
        await using (var db = CreateContext())
            await new EfConversationRepository(db).GetOrCreateAsync(winner);

        await using var loser = CreateContext();
        var result = await new EfConversationRepository(loser).GetOrCreateAsync(NewConversation(subject));

        result.Id.Should().Be(winner.Id);
        await using var read = CreateContext();
        (await read.Conversations.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task The_same_subject_in_another_tenant_gets_its_own_conversation()
    {
        var subject = NewRef();
        await using (var db = CreateContext())
            await new EfConversationRepository(db).GetOrCreateAsync(NewConversation(subject));
        await using var other = CreateContext();
        var created = await new EfConversationRepository(other).GetOrCreateAsync(NewConversation(subject, Guid.NewGuid()));

        await using var read = CreateContext();
        (await read.Conversations.CountAsync()).Should().Be(2);
        (await new EfConversationRepository(read).GetBySubjectAsync(TenantId, subject))!.Id.Should().NotBe(created.Id);
    }

    [Fact]
    public async Task AddParticipantIfMissing_inserts_once()
    {
        var conversation = NewConversation(NewRef());
        await using (var db = CreateContext())
            await new EfConversationRepository(db).GetOrCreateAsync(conversation);

        ConversationParticipant Row() => new()
        {
            Id = Guid.NewGuid(), TenantId = TenantId, ConversationId = conversation.Id, EmployeeId = Me,
            JoinReason = ConversationJoinReasons.Base, AddedAt = _clock.UtcNow
        };
        await using var a = CreateContext();
        (await new EfConversationRepository(a).AddParticipantIfMissingAsync(Row())).Should().BeTrue();
        await using var b = CreateContext();
        (await new EfConversationRepository(b).AddParticipantIfMissingAsync(Row())).Should().BeFalse();
        await using var read = CreateContext();
        (await new EfConversationRepository(read).ListParticipantsAsync(TenantId, conversation.Id)).Should().ContainSingle();
    }

    [Fact]
    public async Task ListMessages_pages_newest_first_before_a_cutoff_and_loads_mentions()
    {
        var conversation = NewConversation(NewRef());
        var messages = new List<ConversationMessage>();
        await using (var db = CreateContext())
        {
            var repo = new EfConversationRepository(db);
            await repo.GetOrCreateAsync(conversation);
            for (var i = 0; i < 3; i++)
            {
                _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
                var m = NewMessage(conversation.Id, Me, $"<p>{i}</p>");
                messages.Add(m);
                await repo.AddMessageAsync(m, i == 2
                    ? [new ConversationMessageMention { Id = Guid.NewGuid(), TenantId = TenantId, MessageId = m.Id, EmployeeId = Other }]
                    : []);
                await db.SaveChangesAsync();
            }
        }

        await using var read = CreateContext();
        var repoRead = new EfConversationRepository(read);
        var newest = await repoRead.ListMessagesAsync(TenantId, conversation.Id, before: null, take: 2);
        newest.Select(m => m.BodyHtml).Should().Equal("<p>2</p>", "<p>1</p>");
        var older = await repoRead.ListMessagesAsync(TenantId, conversation.Id, before: newest[1].CreatedAt, take: 10);
        older.Select(m => m.BodyHtml).Should().Equal("<p>0</p>");
        var mentions = await repoRead.ListMentionsAsync(TenantId, messages.Select(m => m.Id).ToList());
        mentions.Should().ContainSingle().Which.Value.Should().Equal(Other);
    }

    [Fact]
    public async Task CountUnread_counts_others_messages_after_my_last_read_per_subject()
    {
        var subject = NewRef();
        var quiet = NewRef();
        var conversation = NewConversation(subject);
        var quietConversation = NewConversation(quiet);
        await using (var db = CreateContext())
        {
            var repo = new EfConversationRepository(db);
            await repo.GetOrCreateAsync(conversation);
            await repo.GetOrCreateAsync(quietConversation);
            _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
            await repo.AddMessageAsync(NewMessage(conversation.Id, Other, "<p>before read</p>"), []);
            await db.SaveChangesAsync();
            await repo.AddParticipantIfMissingAsync(new ConversationParticipant
            {
                Id = Guid.NewGuid(), TenantId = TenantId, ConversationId = conversation.Id, EmployeeId = Me,
                JoinReason = ConversationJoinReasons.Base, AddedAt = _clock.UtcNow, LastReadAt = _clock.UtcNow.AddSeconds(30)
            });
            _clock.UtcNow = _clock.UtcNow.AddMinutes(1);
            await repo.AddMessageAsync(NewMessage(conversation.Id, Other, "<p>new</p>"), []);
            await repo.AddMessageAsync(NewMessage(conversation.Id, null, "Anu added Priya"), []);
            await repo.AddMessageAsync(NewMessage(conversation.Id, Me, "<p>mine</p>"), []);
            conversation.LastMessageAt = _clock.UtcNow;
            repo.Update(conversation);
            await db.SaveChangesAsync();
        }

        await using var read = CreateContext();
        var counts = await new EfConversationRepository(read).CountUnreadAsync(TenantId, Me, new[] { subject, quiet, NewRef() });

        counts.Should().ContainSingle().Which.Should().Be(new KeyValuePair<ItemRef, int>(subject, 2));
    }

    [Fact]
    public async Task ListAddedSubjects_returns_the_source_items_where_the_employee_was_added()
    {
        var addedTo = NewRef();
        var baseOf = NewRef();
        var otherSource = new ItemRef("leave", "request", Guid.NewGuid());
        await using (var db = CreateContext())
        {
            var repo = new EfConversationRepository(db);
            foreach (var (subject, reason) in new[] { (addedTo, ConversationJoinReasons.Added), (baseOf, ConversationJoinReasons.Base), (otherSource, ConversationJoinReasons.Added) })
            {
                var c = await repo.GetOrCreateAsync(NewConversation(subject));
                await repo.AddParticipantIfMissingAsync(new ConversationParticipant
                {
                    Id = Guid.NewGuid(), TenantId = TenantId, ConversationId = c.Id, EmployeeId = Me, JoinReason = reason, AddedAt = _clock.UtcNow
                });
            }
        }

        await using var read = CreateContext();
        (await new EfConversationRepository(read).ListAddedSubjectsAsync(TenantId, Me, "work")).Should().Equal(addedTo);
        (await new EfConversationRepository(read).ListAddedSubjectsAsync(TenantId, Other, "work")).Should().BeEmpty();
    }

    [Fact]
    public async Task CountUnread_ignores_conversations_the_employee_is_not_a_participant_of()
    {
        var subject = NewRef();
        var conversation = NewConversation(subject);
        await using (var db = CreateContext())
        {
            var repo = new EfConversationRepository(db);
            await repo.GetOrCreateAsync(conversation);
            await repo.AddMessageAsync(NewMessage(conversation.Id, Me, "<p>hi</p>"), []);
            conversation.LastMessageAt = _clock.UtcNow;
            repo.Update(conversation);
            await db.SaveChangesAsync();
        }

        await using var read = CreateContext();
        (await new EfConversationRepository(read).CountUnreadAsync(TenantId, Other, new[] { subject })).Should().BeEmpty();
    }

    [Fact]
    public async Task PeopleDirectory_finds_active_employees_of_the_tenant_by_name_regardless_of_reporting_line()
    {
        Employee E(string first, string last, int status = EmploymentStatusIds.Active, Guid? tenant = null) => new()
        {
            Id = Guid.NewGuid(), TenantId = tenant ?? TenantId, UserId = Guid.NewGuid(), EmployeeNumber = first,
            FirstName = first, LastName = last, Email = first + "@example.com", EmploymentStatusId = status,
            HireDate = new DateOnly(2026, 1, 1)
        };
        var priya = E("Priya", "Raj");
        var priyanka = E("Priyanka", "Das");
        var leaver = E("Priyam", "Gone", EmploymentStatusIds.Terminated);
        var otherTenant = E("Priya", "Elsewhere", tenant: Guid.NewGuid());
        var bala = E("Bala", "Kumar");
        await using (var db = CreateContext())
        {
            db.Employees.AddRange(priya, priyanka, leaver, otherTenant, bala);
            await db.SaveChangesAsync();
        }

        await using var read = CreateContext();
        var directory = new EfConversationPeopleDirectory(read);

        (await directory.SearchActiveAsync(TenantId, "pri", 20)).Should().BeEquivalentTo(new[] { priya.Id, priyanka.Id });
        (await directory.SearchActiveAsync(TenantId, "das", 20)).Should().Equal(priyanka.Id);
        (await directory.SearchActiveAsync(TenantId, "priya raj", 20)).Should().Equal(priya.Id);
        (await directory.SearchActiveAsync(TenantId, null, 2)).Should().HaveCount(2);
    }

    private ApplicationDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(_connectionString)
            .UseSnakeCaseNamingConvention()
            .Options;

        return new SqliteTestApplicationDbContext(
            options,
            new AuditableEntityInterceptor(new AnonymousCurrentUser(), _clock),
            new SoftDeleteInterceptor(_clock),
            new DomainEventDispatchInterceptor(new NoOpPublisher()),
            new TenantContextAccessor());
    }

    private sealed class TestClock : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = new(2026, 10, 13, 0, 0, 0, TimeSpan.Zero);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow.UtcDateTime);
    }

    private sealed class NoOpPublisher : IPublisher
    {
        public Task Publish(object notification, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification => Task.CompletedTask;
    }
}
