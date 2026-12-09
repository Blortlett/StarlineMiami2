# Writing mail

Every computer has a **Mail** program. Players get `<SteamName>@qmail.com` the first time the host sees them (it never
changes after that). Logged in as the resident of a cracked NPC house, Mail shows *their* inbox instead.

All mail is data: `.mail` files in `Assets/mail/` (plain JSON, or edit them in the editor's inspector). A new file is
picked up automatically. There are two kinds.

## Filler (`"Kind": "Filler"`)

A pool of spam/newsletters/personal chatter. Every NPC inbox is dealt 4-9 of them from all filler packs together,
seeded per machine (same machine = same inbox every run). `Weight` makes one show up more (2 = twice as often).

```json
{
  "Kind": "Filler",
  "Messages": [
    { "From": "deals@megasavings.biz", "Subject": "{first}, your oxygen is overpriced",
      "Body": "Dear valued breather,\n\nSwitch to [[cyan]]AirLite[[/]] today!", "Weight": 1 }
  ]
}
```

## Story chains (`"Kind": "Chain"`)

A quest line. Message 1 is sent when the chain starts; each message can hand out an `Objective` (shown in the quest log
and tracker) and waits for its `Done` condition, then pays `Reward` and sends the next message after its `Delay`
(seconds). After the last message's condition the chain is finished.

Players start with no quests. When a story email arrives, the quest log gets a **New Mail - Check your mail on a
computer** quest. The email's objective is only taken on once it's read: before that its `Done` condition isn't
checked, so `earn` and `event` steps count from the moment the player reads the email.

| Field | Meaning |
|---|---|
| `Title` | Quest name in the quest log. |
| `AutoStart` | Start for every player as soon as they join. |
| `StartAfter` | Start once that chain (file name, no extension) is finished. Chain files together this way. |
| `Objective` | Text of the objective this email gives. Empty = no objective (just story). |
| `Done` | When the step is done (below). Empty = straight away. |
| `Reward` | Credits paid when `Done` is met. |
| `Delay` | Seconds after the previous step before this email arrives. |

`Done` conditions:

- `read` - the player opened this email
- `credits 2000` - has at least 2000 CR
- `earn 1500` - gained 1500 CR since the email was read
- `item items/foo.item 2` - carrying it (count optional)
- `event <name>` - game code fired that event *after* the email was read

Built-in events: `hack_login` (logged into a resident's account they don't own, via the login screen or ssh),
`hack_door` (unlocked a house door from someone else's terminal), `loot_house` (opened a house loot crate),
`bypass_bought` (bought a security bypass), `ship_bought` (bought a ship at a shipyard), `ship_boarded` (boarded the
bought ship, it's theirs now), `ship_jump` (arrived from a jump drive trip aboard their own ship).
Fire your own from code (host side):

```csharp
MailServer.Fire( pilot, "bypass_bought" );
```

## Text

`{name}`, `{first}` and `{address}` become the reader's. Colour with the terminal tags: `[[cyan]]`, `[[green]]`,
`[[yellow]]`, `[[red]]`, `[[magenta]]`, `[[blue]]`, `[[dim]]`, `[[bold]]`, closed with `[[/]]`. `\n\n` = new paragraph.

## The first chain (Wren)

`wren_01_money` (auto) → `wren_02_bypass` → `wren_03_breakin` → `wren_04_hack` → `wren_05_ship` (buy a ship, board
it, jump to another planet; ends with the developer's thanks-for-playing email, the end of the questline).

Nothing is saved: mail and chain progress reset when the server restarts, like the rest of the computers.
