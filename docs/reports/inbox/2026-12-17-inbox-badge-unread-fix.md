# Inbox rail badge stuck at 9+ — test report

Branch: `fix/inbox-badge-text-only-unread` (commit `f180a4806`, from `origin/development`). Decision: DEC-270.

## Problem (UAT, 2026-12-17)
Inbox rail badge shows **9+**. Every chat is read, and the **Pending** tab says "Nothing waiting on you".

## Root cause
- Badge = `pendingReceived + unreadMessages` (`inbox.store.ts`).
- `unreadMessages` comes from `EfConversationRepository.CountUnreadInListedChatsAsync`. It counted **every message kind except evidence**: case cards and system lines such as "approved by …", "group created" and "escalated".
- Chat list rows count **text only** (`InboxChatService.RowsAsync` → `CountUnreadByConversationAsync(textOnly: true)`).
- So the chats never show as unread in the list, but the badge counts them. The count clears only when each chat is opened.

## Fix
Add `m.Kind == ConversationMessageKinds.Text` to `CountUnreadInListedChatsAsync`. Badge and list now use the same rule. Open cases still reach the badge through `pendingReceived`.

## Evidence so far

### 1. Unit tests
Full unit suite: **9414 / 9414 passed** after the fix. The updated test failed before the fix.

### 2. Local DB, real seeded data (2026-12-17, local SQL Server `OnevoDb`, Dapi tenant)
Same unread filters as the badge query (not muted, listed chats, not own messages, after `last_read_at`). Old rule vs new text-only rule:

| User | Badge, old rule | Badge, text only (fix) |
|---|---|---|
| Nadesh Coomaraswamy | 194 | 68 |
| Dapi Owner | 110 | 34 |
| Abitha Devendran | 53 | 20 |
| Mathusanth Kumaran | 53 | 20 |
| Test TeamLead | 14 | 8 |
| Test HRUser | 11 | 4 |

The difference is all `case` and `system` messages (case cards, "escalated", "approved/rejected" lines). The chat list never shows these as unread.

### 3. UI before and after (local, 2026-12-17)
Same local DB, same frontend (`https://dapi.localhost:4200`). "Before" = API built from the worktree with the fix reverted. "After" = API restarted from commit `f180a4806`. No chat was opened between the two runs, so the data is identical.

User: **Nevi Peiris** (`nevi.peiris@dapi.test`, seeded by `WorkManagementDapiDemoSeeder`). Chosen because the old rule puts the badge over 9 and the fix brings it under 9, so the change is visible.

| | Before (old rule) | After (fix) |
|---|---|---|
| `GET /api/v1/inbox/counts` | `pendingReceived: 1`, `unreadMessages: 11` | `pendingReceived: 1`, `unreadMessages: 4` |
| Rail badge (`pendingReceived + unreadMessages`) | **9+** (12) | **5** |
| Inbox list | 2 chats; only Mathusanth Kumaran has an unread chip (5) | same |
| Pending tab | 1 item | same |

The Inbox list and Pending tab do not change: the fix only changes what the badge counts. The 7 messages dropped from the badge are case cards and system lines that the list never showed as unread.

| | Before | After |
|---|---|---|
| Rail badge | ![before badge](2026-12-17-inbox-badge-unread-fix/before-1-rail-badge.png) | ![after badge](2026-12-17-inbox-badge-unread-fix/after-1-rail-badge.png) |
| Inbox, All | ![before all](2026-12-17-inbox-badge-unread-fix/before-2-inbox-all.jpg) | ![after all](2026-12-17-inbox-badge-unread-fix/after-2-inbox-all.jpg) |
| Inbox, Pending | ![before pending](2026-12-17-inbox-badge-unread-fix/before-3-inbox-pending.jpg) | ![after pending](2026-12-17-inbox-badge-unread-fix/after-3-inbox-pending.jpg) |

Raw responses: [before](2026-12-17-inbox-badge-unread-fix/before-4-inbox-counts.json), [after](2026-12-17-inbox-badge-unread-fix/after-4-inbox-counts.json).

Extra "before" evidence for a heavy user, Nadesh Coomaraswamy: `unreadMessages: 194`, badge 9+, while the list shows a few unread chips ([badge](2026-12-17-inbox-badge-unread-fix/before-nadesh-rail-badge.png), [list](2026-12-17-inbox-badge-unread-fix/before-nadesh-inbox-list.jpg)). Nadesh has 68 real unread text messages, so the badge stays 9+ after the fix too, which is correct.

### Observation (not caused by this fix)
For Nevi the Mathusanth chat row shows **5** unread, while the badge's text-only count is **4**. Both numbers are the same before and after the fix, so this is a separate one-message difference between `CountUnreadByConversationAsync(textOnly: true)` and `CountUnreadInListedChatsAsync` (for example hidden messages or author rules). Worth a small follow-up check; it does not affect the 9+ bug.

## Still to do
- Integration test `DataDependentQueryTests` on SQL Server (it runs in CI).
