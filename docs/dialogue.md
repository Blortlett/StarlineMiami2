# Dialogue

Two modes, both written as data under `Assets/dialogue/` (no code needed for new lines or conversations).

## Loose mode: barks (`.barks`)

An NPC says something out loud as a player walks past, shown as a speech bubble over its head for a few seconds. It isn't
aimed at the player and never stops anyone.

- The host rolls once per walk-past (player comes within `Dialogue.BarkRange`, ~6.5 m). The chance depends on who the NPC
  is (`Dialogue.BarkChance`: civilians 30%, homeless 50%, police 35%, gangs 55%). Each NPC then waits ~25 s, and a player
  hears at most one bark every 3.5 s.
- Who speaks is the NPC's role: `Civilian`, `Homeless`, `Police`, `Gang` (alley crews). Fleeing, fighting or dead NPCs
  don't bark.
- A standing NPC turns to the player as it speaks; a walking one keeps walking.

```json
{
  "Speaker": "Civilian",
  "Lines": [
    { "Text": "Air smells like burnt wiring again.", "Mood": "Grumpy", "When": "Always", "Weight": 1 },
    { "Text": "Whoa - put that thing away!", "Mood": "Grumpy", "When": "PlayerArmed", "Weight": 2 }
  ]
}
```

- `Mood` sets the bubble colour: `Neutral` (white), `Friendly` (green), `Grumpy` (amber), `Hostile` (red).
- `When`: `Always`, `PlayerWanted`, `PlayerNotWanted`, `PlayerArmed`, `PlayerUnarmed`, `PlayerHurt` (under half health).
- `Weight`: how often it's picked compared with the other lines (1 = normal).
- Every pack for a speaker goes into one pool, so you can add a new file (for example `civilian_xmas.barks`) without
  touching the old ones.

## Direct mode: conversations (`.convo`)

Press **E** on a calm NPC (the prompt says "Talk to *name*"). The player is held in place, the two face each other and the
camera eases in. The NPC's words type out at the bottom of the screen one page at a time. The player answers with the
mouse or the **1-9** keys. **Space / E / Enter / click** skips the typing or turns the page, and **Esc** leaves.

The conversation ends if either of you is hurt, the NPC becomes busy (it flees or a fight starts) or you move apart.

```json
{
  "Speaker": "Homeless",
  "Weight": 1,
  "When": "",
  "Nodes": [
    {
      "Id": "start",
      "Text": "Ah, a visitor!\n\nYou wouldn't have a credit or five for an old pilot, would you?",
      "Choices": [
        { "Text": "Here's 5 credits.", "Next": "tip", "Action": "pay 5" },
        { "Text": "No.", "Next": "no" },
        { "Text": "Get out of this house.", "Next": "insult" }
      ]
    },
    { "Id": "tip", "Text": "Bless you!" }
  ]
}
```

- **Nodes**: the first node is the start. In `Text`, a blank line (`\n\n`) starts a new page. A node with no `Choices`
  ends the conversation with a single `[Leave]` answer.
- **Next**: the `Id` of the node to go to. Leave it empty, or write `end`, to end the conversation.
- **Condition** on a choice: if it doesn't hold, the choice is greyed out and shows the reason. Set `HideIfUnavailable`
  to hide it instead. Conditions are separated by spaces, and all of them must hold: `credits 50`, `has items/x.item 3`, `wanted`, `!wanted`,
  `armed`, `!armed`. A `pay N` action also counts as `credits N`.
- **Action** on a choice: the host runs it, and several actions are separated by `;`. The options are:
  - `pay 20`: the player pays 20 CR.
  - `give 20`: the player gets 20 CR.
  - `event name`: fires a mail-chain event (`MailServer.Fire`, see [mail.md](mail.md)).
  - `aggro`: a homeless NPC or alley crew turns on the player.
  - `flee`: a civilian runs off.
- **When** on the conversation: it's only picked when this condition holds (for example `armed` for a nervous version).
  **Weight** makes it more likely to be picked; the armed and wanted variants use 3.
- Text can use `{npc}` (the NPC's name), `{player}` and `{first}` (the player's name and its first word).

**Picking**: an NPC of a given kind picks one of its speaker's conversations, seeded by the NPC and by how many times you've
talked to it. The same person opens the same way the first time and may say something else the next time.

**Names** come from the NPC's id, so they're the same on every machine. Police are called "Officer *Surname*", gang
members get a street name and homeless people only a first name.

## Drug deals with residents

Made in code (`Code/Dialogue/DrugDeals.cs`), not in a `.convo`, because the drug and the amount change every time.

- **They ask:** each conversation with a resident has a 40% chance (`DrugDeals.AskChance`) to open with them asking for
  1-3 g of a random drug instead of their usual chat.
- **You offer:** every other resident conversation gets a `[Quietly] Looking to buy anything?` answer on its first node.
  50% (`PitchChance`) then ask for 1-3 g; the rest get scared, run off and report you (+1 wanted star).
- They pay 1.5x the dealer's single-gram price (`PriceScale`): Alien Cloves 30, Space Rocks 60, Moon Juice 90 CR a gram,
  so an ounce from a black market dealer sold by the gram is the profit. The sell answer is greyed out until you carry
  the grams (condition `has <item path> <count>`).
- The host rolls both outcomes before each conversation and syncs them (`NpcCharacter.DrugAskItem` / `PitchItem`);
  answers go to `PlayerInventory.RequestDrugDeal`, which checks against the same roll. Test: `Tools/tests/drug_deals.cs`.

## Story and staff NPCs

Add an **NPC Talk** component to a placed NPC (it also needs `NpcCharacter`), then set:

- `Conversation` to its own `.convo`, with `Speaker: Custom` so random NPCs never pick it;
- `DisplayName` and `Role`, shown in the header (for example "Bartender").

A placed NPC with no role talks only when its `NpcTalk` has a conversation. If an NPC has another use, such as a black
market dealer's shop, that use takes the E key instead.

## Code map

| File | What |
|---|---|
| `Code/Dialogue/DialogueAssets.cs` | `BarkPack`, `Conversation`, nodes and choices (the data). |
| `Code/Dialogue/Dialogue.cs` | Tuning, picking lines and conversations, conditions, host actions, names. |
| `Code/Dialogue/NpcCharacter.Dialogue.cs` | Host: `TalkSpeaker` / `CanTalk` (synced), barks (`Bark` RPC), holding the NPC in a conversation. |
| `Code/Dialogue/NpcTalk.cs` | The "Talk" interactable on every on-foot NPC. |
| `Code/Dialogue/DialogueSession.cs` | Client: the running conversation (pages, typing, answers). |
| `Code/Dialogue/PlayerInventory.Dialogue.cs` | `RequestTalk` / `RequestDialogueChoice` host RPCs. |
| `Code/UI/DialoguePanel.razor`, `Code/UI/SpeechBubbles.razor` | The conversation box and the bark bubbles. |

Test: `Tools/tests/dialogue.cs`. New asset types need an editor restart before `ResourceLibrary` loads them.
