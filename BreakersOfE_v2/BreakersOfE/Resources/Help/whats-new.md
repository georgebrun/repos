# What's New in 2.2.2
> 2.2.2's hidden sets, the token's picture in Other Side, more of the playtest table (protection, hexproof, ward, evasion and more cards done for you) and smaller fixes; 2.2.1's fixes (card pictures from Scryfall's new links, page titles, the card window on the Edit pages, the gallery's arrow keys); 2.2.0's playtest table (a work in progress), the Commander Brackets of December 14, 2026, and the commander's picture in What can I build?; 2.1.4's two-sided tokens, one row each; 2.1.3's phone lists by Dropbox; 2.1.2's phone lists; 2.1.1's two-sided tokens; and 2.1.0's deck builder.

## 2.2.2: Hidden sets
- Sets you'll never collect (Alpha and Beta, the Un-sets, World Championship decks …) can be hidden: **Settings → Hidden sets → Choose Hidden Sets…**. They're left out of the Card Pool's tables, searches and filter lists and the Edit pages' card lists, so you get fewer hits. Tick a whole release, a whole section (**Hide All**), or with **▸** just one of a release's sets (its Commander decks but not the set, say).
- Nothing is deleted: decks, imports and prices still know them, and your collection, decks, Trade Binder and Want List show every card you have.
- **The Sets page** puts hidden releases in a **Hidden** section at the end, greyed. Right-click any tile to **Hide** or **Show** it; **Hidden: Shown / Left Out** takes them off the page. See [[hidden-sets]].

## 2.2.2: Other Side shows the token
- Picking the token on the back of a two-sided token (adding a token, or **Two-Sided… / Other Side…**) shows its picture on the right, so you can see you've got the right one. See [[two-sided-tokens]].

## 2.2.2: Playtest table (work in progress)
- **Protection, hexproof, shroud and ward:** picking a target that can't be targeted tells you why; blockers that can't block are greyed with the reason; ward asks whether its cost is paid (life is paid for you) and counters the spell or ability if not. Protection stops damage, blocks and Auras (an Aura it's protected from falls off).
- **Blocking rules:** fear, intimidate, shadow, skulk, landwalk (nonbasic, legendary, snow and more), "can block only creatures with flying", "can't be blocked by / except by". A blocker you tap for an ability after blocking keeps blocking.
- **Wither and infect** put -1/-1 counters on creatures; **extra land plays** from your cards are allowed by themselves (past that, the table asks).
- **Play from exile or the graveyard:** a card a spell or ability lets you play this turn has **Play** on its menu there.
- More cards done for you: anthems that include the card itself, damage prevention, once-each-turn triggers, triggers from the graveyard, "that much damage / life", and death triggers.
- Resolving no longer pauses for a second on a full table.

## 2.2.2: Smaller fixes
- The Sets and Decks pages no longer show an empty card panel; elsewhere, with no card picked, the panel says so instead of showing empty labels.
- **Collection value over time** (Statistics) and the card window's price chart space their points by date, and the last date isn't cut off.
- Help's topic list wraps long names instead of cutting them off.
- An empty Trade Binder, Want List or collection table says where to add cards.
- On slower computers, the Sets page shows **Building the set list…** and a big gallery **Laying out … cards** while they work, so BoE never looks frozen.

## 2.2.1: Fixes
- **Card pictures:** Scryfall is moving its pictures to a new format and ends most of its old ones on January 1, 2027. BoE now reads Scryfall's new picture links. Run **Update Database** once after installing so your card list has them; pictures you already have stay.
- **Page titles:** a long title (a set with a long name) no longer covers the buttons. When it doesn't fit beside them, it goes on its own line above them, whole. On the Edit deck page, the deck table is titled **Deck**: the deck picker above it already names the deck.
- **The card window on the Edit pages:** double-click the picture in the side panel, as in View mode. Double-click again to close it.
- **The side panel on the Edit pages** follows a click on a card that's already selected in the other table (the panel showed the other table's card before).
- **Gallery keys:** ← → move one card, ↑ ↓ one row, Home and End to the first and last card, Page Up and Page Down a screenful; the side panel follows. Shift extends the selection on the Edit pages.
- BoE names itself to the sites it reads (Scryfall, EDHREC, GitHub, Wizards) with its real version number.

## 2.2.0: Playtest table (work in progress)
- **▶ Playtest** on a deck (Edit → Decks, or View → Decks) opens a table to play the deck by yourself, or against another of your decks: draw, mulligan, play lands and spells, pay mana, attack and block, tokens, counters, and Undo for any move. See [[playtest]].
- Many cards' abilities are done for you; others are reminders you do yourself. **It's still a work in progress and not every card works yet.** A yellow note at the top of the table says so, and anything it misses can be done by hand from the card's menu.

## 2.2.0: Commander Brackets, December 2026
- The brackets have their new names: **1 Exhibition, 2 Battlecruiser, 3 Clash, 4 High-Power, 5 Unlimited**.
- The new rules, on the Build page, in Guided Build, on Deck Statistics → **Bracket** and on the **Rule 0 Sheet**: Clash allows up to 3 Game Changers but no **Permanent Fast Mana** ones (Ancient Tomb, Chrome Mox, Mana Vault …) and no two-card combos; High-Power allows up to 6 Game Changers, at most 3 of them fast mana, plus combos and extra turns; mass land denial is Unlimited only.
- Run **Update Database** for the rest: Griselbrand and Sylvan Primordial unbanned, and the Game Changers list's new and removed cards, come from Scryfall.
- Your decks aren't changed: Deck Statistics simply works out their bracket by the new rules when you open them. See [[statistics]] and [[build]].

## 2.2.0: What can I build?
- The commander you pick shows its picture on the right (both, for a partner pair), from your own copy when you have one. Double-click it for the larger card window.

## 2.1.4: Two-sided tokens, one row each
- A two-sided token card is one row of its own now, **Officer // Treasure**, with its own quantity, Used and Available, and one line in a deck. Your existing pairs are converted the first time this version starts (backed up first). See [[two-sided-tokens]].
- Fixed: a two-sided token you own and haven't used could refuse to go into a deck, because its copies were counted on the wrong side's row.

## 2.1.3: Phone lists by Dropbox
- **Connect Dropbox…** in **Settings → Phone lists** (or **📱 Phone…**): BoE sends your Trade Binder and Want List straight to your Dropbox as they change, and the BoE Lists page on your phone gets them by itself each time you open it. Sign in once on each; no picking files, no Update, no Dropbox app needed. See [[phone-lists]].
- **Free Dropbox account** link and steps, for anyone without one.
- BoE only gets its own folder in your Dropbox (Apps › Breakers of E Lists). The cloud drive folder way still works without Dropbox.
- A new How-To, **Scan Cards with Your Phone**: scan with the free ManaBox app, import the file. See [[howto-scan]].
- Fixed: the Other Side window no longer shows a sideways scroll bar it doesn't need.
- Fixed: Suggested Tokens now claims a foil copy you already own.

## 2.1.2: Phone lists
Your Trade Binder and Want List on your phone, iPhone or Android, for the store or a trade. See [[phone-lists]].
- **📱 Phone…** on the Trade Binder and Want List (or **Settings → Phone lists**): BoE keeps a file, **BoE Lists.json**, in your cloud drive (OneDrive, Google Drive, iCloud Drive or Dropbox) up to date by itself as your collection changes.
- The **BoE Lists** page on your phone opens it: pictures, the full set name, search, filters by color or deck, prices and your asking prices. Scan the QR code in Settings, add it to your Home Screen, and it opens like an app, even without signal.
- Only the Trade Binder and Want List go in the file, never the rest of your collection or your decks. Free, with no account to make.

## 2.1.1: Two-sided tokens
Many tokens have another token on the back, and Scryfall lists each side as its own token. Now BoE knows they're one card. See [[two-sided-tokens]].
- **Adding a token asks what's on its other side**: the card pool's tokens of that release, all its token sets. Pick it and both go in, paired; or **Single-Sided**. Tokens from before two-sided ones existed (2012) don't ask.
- Each side keeps its own row, showing the other: **Treasure // Angel**. The totals count each card once.
- A deck that takes one side takes the card: the other side shows as **Used**, with the deck in "Used in".
- **Show Other Side** in the card panel and the card window.
- Removing one side removes the other; changing finish, language or condition moves both. [Ctrl+Z] puts both back, paired.
- **Two-Sided…** and right-click → **Other Side…** / **Unpair** to fix a pair; **Export / Import Two-Sided Pairs…** to share them.
- **Suggested Tokens** finds a token on either side of your cards (and either face of a double-faced token), with a **Prefer** choice; one card that's both tokens a deck makes is used for both. Print slips print both sides, or one.
- Guided Build: a pick past the guide's target says "over the guide".

## 2.1.0: Build a deck
**Edit → Decks → Build** drafts a deck from your collection, with a reason for every card. See [[build]].
- **Commander** (with partners and Backgrounds) or **60-card** for a format you pick: Standard, Pioneer, Modern, Legacy, Vintage, Pauper and more.
- **Only your free copies**, or your collection plus cards to get within a spend limit; an optional cap on the whole deck's value.
- Aims for the **Commander Bracket** you pick (Game Changers, two-card combos, land denial, extra turns).
- A **guide** (lands, ramp, card draw, removal …) you can change or switch off; 60-card decks also get a **mana curve**, **key cards** and **plan words**.
- **Guided Build** lets you pick the cards for each job yourself. **What can I build?** ranks your commanders, partner pairs or color combinations by how much of a deck you already own.
- **Swap options**: the cards that just missed go in the sideboard, unclaimed, to swap in after testing.
- **Accept** makes the deck: your free copies claimed, the rest on the Want List for it, its tokens offered, a version saved.
- **Rule 0 Sheet** for the table, from the draft or from Deck Statistics.

## 2.1.0: Decks
- **Versions…**: save a version with a note, compare versions, restore one. See [[decks]].
- **Tear Down** asks what to do with the deck's Want List cards: keep them for the Collection or remove them.
- **Move to Main / Move to Sideboard** claim and free copies, so the sideboard can hold swap options.
- **Deck Statistics** has new **Combos** and **EDHREC** tabs, the **saltiest cards** on Overview, and a real two-card combo check on **Bracket**. See [[statistics]].
- View → Decks counts the main deck only; a sideboard shows on the tile's second line.

## 2.1.0: Cards
- **Tags** (Scryfall's card tags), **Links** (EDHREC, Scryfall, Commander Spellbook) and **Salt** in the card panel and card window. Right-click → **Open on ▸** on Edit pages. See [[card-details]].
- **Update Database** now also downloads card tags, Commander Spellbook's combos and EDHREC's salt scores. See [[update-database]].

## 2.1.0: Want List
- Every want is **for** a deck or for your **Collection** (the **For** column). See [[want-list]].
- **Got It** puts the copies in your collection and claims them for the decks they were for.
- Add to the Want List from Edit → Collection and from a deck's missing cards.

## 2.1.0: Print slips
- Print **token slips** from Suggested Tokens, and card slips (marked PROXY) from the Want List and a deck's table.

## 2.1.0: Fixes
- Export leaves Oversized cards out unless you tick them.
- A second Update Database right after the first no longer fails while the keyword list is still being rebuilt.
