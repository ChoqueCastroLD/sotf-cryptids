# Cryptids of the Forest

Optional cryptid minibosses for Sons of the Forest, built on the game's own AI, animations, ragdolls and items. The first one is the Slender Man.

## The Slender Man

### The note
An oak that can't be cut stands alone with a torn note nailed to it, under two crossed sticks. The note is a real paper item ("Torn Note"): pick it up and read it in your hand like any other note. Nothing happens until someone takes it, so you choose when he comes.

### When it is taken
- Everyone within 300 m gets the same burst of static at the same moment. Each of them sees him standing about ten metres away, in a different place, and then he is gone.
- A cannibal is suddenly standing right behind whoever took the note. He appears behind it, lifts it by the head and crushes it in his hand. The body stays where it falls.
- From then on he hunts.

### Any hour
- Once the note is taken he hunts by day and by night. He shows himself to stalkers a little more often after dark.

### Phase 1: the fight
- He stalks in a rhythm you can learn: he shows himself about 20 m away, vanishes, shows himself again about 10 m away, vanishes, then appears 3 m behind you. A sting tells you he is there, and you get a beat to turn before he strikes.
- He goes for whoever is most alone, and a little more often for whoever took the note.
- **Don't look at him when he stares back.** Sometimes he stops and his head cocks and buzzes while the static builds: anyone still looking at him when it peaks gets hurt.
- If he grabs you, mash E (or click) to tear yourself free. Friends can also free you by hurting him.
- He never follows anyone into water and never touches a player who is down or still getting back up. Swimmers are safe, but while they swim he shows up on the nearest bank, watching, and can't be hurt either.
- Only the players can wear him down. Mutants and animals that stumble into the fight can't hurt him.
- When a blow does nothing (he is a tree, or busy), you hear the same dull thump instead of a wound.
- Hurt him badly enough and his left arm tears off and drops to the ground. His suit and skin darken as he bleeds.

### Health
He has 4500 health alone (1500 for phase 1, 3000 after it), more with each extra player and each time he has been beaten before. A big blow never skips a phase: it stops at the line.

### The fall
At two thirds of his health he collapses. He thrashes on his back, bleeding, while he turns red and grows. Then he stands back up, taller still, and roars. While he is down, blows draw blood but take nothing.

### Phase 2: the boss
The arm grows back, longer than before. Everything from phase 1 is still there, and he is frantic:
- His head snaps and twitches, he runs, and his blinks come fast, one after another, from one player to the next.
- He lifts players by the head, two at once if they stand together, one in each hand. He only lets go when the others hurt him enough.
- Any cannibal or mutant that comes near him dies first: he appears behind it and pops its head in his hand.
- Below half his health he loses a leg. While he limps he can't blink or charge and takes extra damage, until the leg grows back.
- Torn limbs always grow back where you can see it.

New attacks:
- **Felled trees.** He is gone for about twenty seconds. Around you trees take three blows of an axe nobody holds, shiver and come down toward the players. Get out from under them.
- **The charge.** He appears about 30 m away and runs straight at someone. He barely turns once he is moving: step aside in time and he runs past. Whoever he hits is knocked flat and shoved about 5 m. Trees in his way are snapped. Never more than one charge every 10 seconds.
- **Thrown into a tree.** He lifts a player, turns, and throws them into a nearby trunk. The tree breaks and falls.
- **The tree shield.** Hurt him too much too fast and he plants himself: about ten trees burst out of the ground in a tight ring around him. Twenty seconds later they all fall outward at once, and he is gone.

### Phase 3: the beast
At one third of his health he tries to teleport and fails: he flickers in and out and convulses. From then on he can no longer vanish at will. His body jerks and stutters, and he walks into the players tearing at whoever is nearest. A blow can knock you flat. While you get back up he stands over you and lets you rise, then goes for the next closest player.

### His set pieces
- **The split.** He bursts into copies of himself, one for each player nearby and at least three. They walk at you without blinking and fall in a few hits. Each one that falls is dragged up into a crackling black orb hanging above the fight. When the last copy dies, the orb drops him back into the fight.
- **The silence.** He is gone. For twenty seconds there is no static, no drone, nothing. Then his face fills every screen at once, and one of those faces is really him.

### If you run
If he loses everyone for long enough, he goes back to stalking. He watches from between the trees, takes cannibals and hangs them high in the trees. He keeps part of his wounds, and the hunt starts again when he is hurt.

If everyone in the fight falls, he is simply gone, and the note is back on its oak, waiting for the next one.

### Defeat
He falls, and a bolt of lightning strikes his body and burns it away. Where he stood lies **Slender's Head**, still smouldering, a trophy you keep. Hold it and taunt with it (click, like any severed head): in a burst of static you step up to 20 m to wherever you are looking. If you are looking at a player or a creature, you appear 1 m behind it. It can be used every 5 seconds.

Everyone nearby also receives golden armour, rifle ammo, slugs and flares, as much as they can carry. He returns a day later.

### Commands (console)
- `cryptids_slender_spawn`: he appears in front of you and the hunt starts (host only).
- `cryptids_slender_status` shows his state. `cryptids_slender_note_location` takes you to the note.
- `cryptids_slender_wake`, `cryptids_slender_manifest`, `cryptids_slender_kidnap`, `cryptids_slender_stalk`, `cryptids_slender_hunt`, `cryptids_slender_wound`, `cryptids_slender_phase`, `cryptids_slender_low`, `cryptids_slender_kill`, `cryptids_slender_split`, `cryptids_slender_screamer`, `cryptids_slender_pattern`, `cryptids_slender_grab`, `cryptids_slender_beast`, `cryptids_slender_fell`, `cryptids_slender_charge`, `cryptids_slender_shield`, `cryptids_slender_throw` and `cryptids_slender_reset` drive the fight for testing (host only).

## Multiplayer
- The host runs him.
- Every player sees and hears him, can take the note, is hunted and grabbed, sees his wounds, the falling trees and the tree shield, is knocked down and thrown on their own screen, and sees the lightning when he dies and gets the spoils.

## Install
Requires [RedLoader](https://github.com/ToniMacaroni/RedLoader) and SonsSdk. Put `CryptidsOfTheForest.dll` and the `CryptidsOfTheForest` folder in `Sons Of The Forest/Mods`.

## Building

Requires the .NET 6 SDK and the game with RedLoader installed, since the project references the game's assemblies.

```
dotnet build -c Release
```

The project expects the game in the default Steam folder. If yours is elsewhere, pass it with `-p:GameDir="<path to Sons Of The Forest>"` or set `GameDir` in a `CryptidsOfTheForest.csproj.user` file. Every build also copies the mod into the game's `Mods` folder; add `-p:DisableCopyToGame=True` to skip that. A Release build also writes a ready-to-install zip to `ReleaseBuild/`.

## Credits
- Slender Man model: "Slender Man" by Noah Summers (repromancer), CC0.
- All sounds are generated in code.

## License
MIT
