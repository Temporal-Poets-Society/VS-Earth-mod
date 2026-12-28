# Earth changelog

What each version changed. What the current version needs and does is in [README.md](README.md).

## 2.3.0 (unreleased; 2.3.0-rc.1 and 2.3.0-rc.2 of 23 December 2026 and 2.3.0-rc.3 to 2.3.0-rc.5 of 24 December for the author's play test)

Needs game 1.23.0-pre.5, Cylinder World 1.2.0 and Hydrology 0.7.0 (their release candidates serve until then).

Fixes and the support floor (before the SU-0013 baseline):

- **Servers with many players no longer stop or fail to save while people join and teleport** (SU-0009, SU-0010, SU-0011, SU-0018, EA-0433,
  decision 0140): the game could shut an Earth server down when about 30 players explored far apart, could not save
  while many joined or teleported, and could throw out a player who joined during a save. Earth now prevents this in its own worlds. A teleport or join that meets a save waits for it. Land is the same.
- **Reeds along rivers and lakes, also in the north** (EA-0338, EA-0349, decision 0136; worlds with plants as around 1318, new land):
  Canada, Siberia and half of Scandinavia had no reeds at all, so no baskets, and the Nile few. Reeds now stand along nearly every bank: cattail up to the tundra, sedge on it, papyrus by the
  Nile to its delta and in the rest of Africa, its giant kin in tropical America, bulrushes and sedges in between. Lakes of the Sahel have them too. In worlds you already play they come on land nobody has visited yet.
- **Real spruce and fir from tree mods take the place of the game's fir** (EA-0339; new land, also in worlds you already play): the game's fir stands for every fir
  and spruce. With Wildcraft Trees half of the trees of Finland, Sweden and eastern Norway were that fir and one in 25 a spruce; now half are spruce. Canada gets its
  balsam fir, white and black spruce and tamarack from Floral Zones' Circumboreal Region the same way. Douglas fir and western red cedar are the main trees
  of the Pacific coast from Vancouver Island to Oregon. With or without mods, larch no longer grows in Norway, Sweden and Finland, where it is not native.
- **Heather and gorse on poor soil, not on black earth** (EA-0357; new land, also in worlds you already play): heather, gorse, lupine, bilberry and cloudberry now ask
  what soil lies there, not how rainy it is. They leave good farmland alone, and cover the wet moors of Scotland, Norway, Brittany and Galicia, where the game's
  rule let none grow. Horsetail grows in wet lands too, on any soil.
- **No common gorse on rich meadows** (EA-0489; with Floral Zones, new worlds): the pack's gorse and Iceland moss stood in dozens on the good soil of Flanders' meadows, the gorse as cream-coloured cushions
  once its bloom was over. They now keep to poor or sour soil, as in Galicia, Wales and on the heaths of the Campine.
- **Bushes in hot deserts also where plants go by climate** (TR-0039; with our Trees mod 0.2.0-rc.20, new worlds): without the range maps the deserts let in only a fixed list of kinds, so none of the mod's
  bushes stood there. The Sahel now has about 12 a chunk, inner Australia 1.6, Arabia 0.5, the driest land none.
- **Floral Zones plants fill more of their ranges** (EA-0348; new worlds): heliconia now grows in most rain forests of its range, where the pack's
  limit of soil fertility, worked out from rain, let hardly any grow. Bush tomato and red mallee in Australia's deserts no longer ask for a forest, and king sago no longer refuses one. How the plants look and how thickly each patch grows is unchanged.
- **No hot springs in Cairo or Baghdad** (EA-0454, decision 0057; new worlds): from Iraq to Tunisia most of the map's hot springs were
  wrongly marked homes, shops and oil wells. 1,631 are gone; those that a name or a second list confirms stay.
  The rest of the world is checked the same way: 883 more are gone, such as those in Casablanca and Kyiv, and 627 real ones come in, such as Helwan and many of Japan's.
- **Hot springs in the mountains** (EA-0454, geothermal rules 6, decision 0057; new worlds): the game makes a hot spring only on nearly level
  ground, so most real ones never appeared, none at all round Kusatsu in Japan at 1:100. A spring on a slope now gets a smaller pool on the nearest level ground, up to 16 blocks away.
- **No story place in the sea** (EA-0446, decision 0016; new worlds): on a start on an island, such as New Zealand,
  a story location could stay where vanilla put it, in open water. Now the search goes on to the nearest land that fits, as far as it takes.
- **Side roads reach the road they end on** (EA-0356, roads rules 5, decision 0110; new worlds): about half of them stopped
  up to 26 blocks beside it, because both courses were smoothed on their own. They now meet it, level with it.
- **A bridge is of one rock** (EA-0264; all worlds with roads): with the game's own rocks, a bridge built partly after a restart could go on in another rock.
  The first rock is now kept with the world. A bridge half built before this version can still change its rock once.
- **No white haze where no rain falls** (EA-0476; all worlds): a cloudburst up to 500 blocks away could wrap you in thick haze for an hour or two under a dry sky, in India's
  July more than a third of all the haze there was, and one right over you could come with clear air. The air is now thick only where the rain or the fog itself is.
- **Earth's messages come in the chat tab you have open** (SU-0024; all worlds): the game now opens the chat on a new tab, Nearby. Earth's notices and late answers
  to `/earth` commands no longer switch you to General.
- **A warning when Rough Seas is installed too** (EA-0140): both mods make the weather, and the two together are not supported. The host
  sees it once in the chat and in the log.
- **Green floods in dry lands** (EA-0188, decision 0145; new worlds): grass, shrubs, scattered
  trees and animals fill the whole natural flood of rivers such as the Nile, the Tigris and the Indus, not a narrow belt by the water.
  The plains have tall grass, Seasons keeps them green, and trees of the river woods stand on them: the Nile acacia along the Nile, the rivers
  of the Sahel and the Indus, the Euphrates poplar from Mesopotamia to the Tarim, in the shapes of the game's acacia and willow. On the Nile from Faiyum to Dongola the acacia comes with
  this version (EA-0462): its map had a hole there, and up to rc.4 umbrella thorns of the same shape stood in its place.
  A mod's own Nile acacia or Euphrates poplar stands there too: before, Iraq's summers kept the poplar away (EA-0461, flood green rules 3).
  Tanta, Mansoura, Baghdad and other cities on these plains are no longer bare sand: the land heights measure roofs, so they had counted as dry desert.
- **The Nile delta is open land, and green fades into the desert** (EA-0466, decision 0145, flood green rules 4 and 5; new worlds): the flood
  plains of dry lands' rivers had so many trees that they looked like a wood, now single trees stand over grass, with groves by the water. Where such a plain ends the
  soil gets poorer and breaks up into patches with sand between them, then islands in the sand, and the grass thins out with it, at every scale. Before, green met sand in one step.
- **Tree mods' own desert trees grow in hot deserts** (EA-0457, decision 0124; new worlds): only acacias, tamarisks, olives and
  Saharan cypresses could. Now a mod's tree also stands where the map of its species says it can. The deserts stay open, with 2 in 100 tries for a tree as before.
- **Wild olives and mangos** (EA-0467; new worlds with trees and plants of their own lands): the game's olive is a normal tree of the wild again from Portugal to Israel, about
  one tree in 18, and scattered in the mountain forests of East Africa; its mango stands in the hill forests from Assam to Burma. Before, a whole district had a handful.
- **Trees know their soil** (EA-0472; new worlds): with the usual settings every tree stood on the same fertile loam, though the ground showed sand or black earth. Pines and birches now
  take a larger share on poor sand, maples on black earth, where a species' soil is known (Europe's trees so far), and trees stay a little smaller on poor ground.
- **Desert trees keep to the desert in the Levant** (TR-0022; new land of every world, with our Trees mod): umbrella thorn, athel tamarisk and saxaul stood on Israel's coast, in Galilee, Judea and
  Lebanon. They now grow in the Arava, by the Dead Sea, in the Judean Desert and the Negev. In Egypt saxaul now grows in Sinai and by the Gulf of Suez only, no longer in the
  Nile delta, and umbrella thorn has left the delta too. The saxaul of Wildcraft Trees keeps to the same places. Nowhere else in the world does their land change.
- **Date palms on the Nile and in North Africa's oases** (EA-0477; new land of every world, with our Trees mod): the date palm ended at Arabia, for botanists count it as brought to Egypt. People had
  grown it there for some three thousand years by 1318, so it now also stands by the water from Egypt and the Jordan to the Atlas and Mauritania.
- **Calabrian pine** (new land of every world, with our Trees mod): Aleppo pine now also stands for its nearest relative of the same look, in Crete, the Aegean islands, Cyprus, southern Turkey and Syria.
- **No straight lines between soils** (EA-0469; new worlds): where two soils met, as on the Serengeti, the border ran dead straight for up to 60 blocks with right corners, the
  cells of the soil map. It now wanders like other edges of the land.
- **Rain reaches every column** (EA-0418; new chunks): the game put a loose stone under the world's floor now and then, and no rain or
  snow fell on that column.
- **Lands with dry summers have the trees their drought allows** (EA-0467, decision 0154, zone rules 3; new worlds): from Gaza
  to Lebanon, and in California, Chile, the Cape and south-western Australia, the forest was equally dense however long the drought. Now Israel's coast and hills,
  Attica, Cyprus and Los Angeles are open, with fewer trees and shrubs, and the wetter ends (Rome, Antalya, Mount Lebanon) carry real forest.
- **More trees in Greece and southern Spain** (EA-0467, zone rules 5; new worlds): by the rule Attica has about 17 % of its land under trees instead of 11, the Argolid 21 to 23 instead of 14 to 18, Seville 25 instead of 18; Israel's coast and hills keep what they had.
- **Dry-season forests of the tropics** (EA-0468, decision 0154, zone rules 4; new worlds): all savanna had the few trees of the Sahel, also where
  it rains enough for a forest. Central India, north-east Thailand, Guinea's inland, the miombo and Australia's north are now woodland, denser with the rain; the Sahel stays as open as it was.
- **Woods in Flanders, Bangladesh and on the Po** (EA-0473, decision 0158, wetland rules 2; new worlds): the wetland map calls flood plains open where
  people cleared them, and draws whole river deltas as marsh with their woods and fields, so these lands stood open. Where people farmed in 1300 the forest is back.
  The Danube delta, the Camargue, Doñana, the Sudd, the marshes of Iraq and the Everglades stay as open as they were.
- **Swamp forest at the mouths of the Amazon and the Niger** (EA-0481, decision 0159, wetland rules 3; new worlds with GLO-90 land heights): the same map draws a large delta as marsh even where forest
  stands today and nobody ever farmed. GLO-90 measures the tops of the trees, so high ground in a flat delta is forest. The west of Marajó, most of the Niger delta, the Atchafalaya and parts of the
  Orinoco have their woods; the grassland of eastern Marajó, the Plain of Reeds, the Danube delta and the Mississippi's mouth stay open.
- **No silver birches in Patagonia** (EA-0456; with our Trees mod, new land of every world): the map had southern Argentina and Chile, where people planted the tree; the list it was made from calls it native there by mistake. The bake now
  knows the list's mistakes and names any land that lies far from all of a tree's others.
- **Rivers run in gentle bends** (EA-0483, decision 0162; new worlds, 1:50 and finer): at 1:10 rivers and brooks ran in ruler-straight
  legs of 50 to 150 blocks with sharp corners, like canals. Now they wind as real ones do, longer bends on broad rivers and small ones on brooks. In a gorge or where the
  real water is mapped they keep their course. A river also no longer jumps from narrow to broad at one spot, as the Wainganga did. At 1:10 this takes some 350 MB more memory.
- **A simpler screen for new worlds** (SU-0025, decision 0161): the one long Earth tab is now four short ones, with plain names and a quarter of the words: the world itself with
  where you start, nature, land and water, and roads.
  - **The size brings the rest** (EA-0488): world height, mountains, river width and small streams fit the size of the Earth unless you choose them. Before, a size chosen by hand kept the height and rivers of the play style: 1:10 came out 384
    blocks high, with small rivers up to five times too wide and no brooks. 1:5 needs no play style any more.
  - **One choice for nature:** Plants and animals where they really live, or anywhere the climate suits: no borders, for plants, trees, animals and forests alike. Plants, animals and forests can still be chosen on their own.
  - Roads of 1318: all, half, few or none. River width is now a share of what fits the size.
  - Every play style makes the same world as before. A server's configuration with the older keys works as it did, and worlds you already play are not touched.
- **Whole crowns on the trees of our Trees mod** (EA-0486; with our Trees mod, new land of every world): Height to first branches took leaves off them too, though they come as ready
  shapes with bare trunks of their own. An old fir on open land lost nearly a third of its leaves. The setting now works on the game's trees and those of other mods only.
- **Names on the Earth tab fit their boxes** (EA-0455): the longest were cut in the closed box, among them the default Earth size. The help of GLO-90 land heights fits a 1080 screen at scale 1.5.
- **A quieter log with a mod that brings its own trees** (EA-0458, EA-0459): some 40 warnings at each start about trees that don't grow in that world are gone; a tree rule that can never grow a tree is named instead.
- **A word to owners about generation threads** (SU-0020): with `MaxWorldgenThreads` above 1 the log says that this is not safe with Earth.
- **New worlds start faster** (SU-0022, decision 0067): laying out the rivers takes 10 to 20 seconds, and every new world did it again. Now a new world of the same size, height
  and river choices takes them from the world before it. An update of Earth keeps them too (EA-0479), unless it changes the rivers themselves.
- **Every start is shorter** (SU-0022, decision 0067; all worlds): before anyone could join, the game made or loaded 49 land columns at
  the middle of the map, where no Earth world begins. Now it is one: about 9 seconds less for a new world with many mods, 5 to 6 for one you already play. A `SpawnChunksWidth` that a server's owner has set stays.
- **No modern reservoirs beside the rivers** (EA-0471, decision 0156; new worlds): 13,800 reservoirs that the lake lists take for natural lakes stood in the land of 1318, from those by London
  over Voronezh's and Minsk's to most of China's. They are land now, and their rivers run through the valleys.
- **Rainy days as at real stations** (EA-0094, decision 0147; new worlds): the same rain falls on more or fewer days, place by place. Perth,
  Sacramento and Seattle come much nearer their records.
- **Green shores round fresh lakes in dry land** (EA-0449, decision 0157; new worlds): lakes and ponds of the Sahel, Anatolia or the Mongolian steppe lay in bare land, though rivers there have a belt of soil,
  grass, bushes and trees. Now they have one too. Salt lakes, salt pans and tidal flats stay bare.
- **Rainforest no longer burns** (EA-0496, decision 0165; new worlds): the Amazon, the Congo and the Western Ghats had burns and thinned stands like dry pine woods. Now
  tropical forest burns by its own dry season: rainforest practically never, teak and dipterocarp woods in light ground fires. Open savanna, Europe, the Mediterranean and temperate North America stay as they were.
- **Great floodplains are rich** (EA-0495, decision 0164; new worlds): the Nile, Sindh, Bengal, the Yellow River, the Yangtze, the Mekong, the Ganges, the Mississippi and the Po
  had medium soil where Mesopotamia had high. Now the floodplain of every great river in warm and temperate land has high-fertility soil, and so has river silt elsewhere. Salt land, dunes, peat and the cold north stay as they were.
- **Deserts no longer end in a straight line** (EA-0482, decision 0160; new worlds): in Sonora, the Sahel or the Gobi bare sand met soil along one ruler-straight line for hundreds of blocks. Now the border swings in bays,
  with patches of sand in the green land, then islands of thin soil in the sand. The deserts are as large as they were.
- **No dry canal trenches** (EA-0123, decision 0146; new worlds): the deep cuts of the Corinth,
  Danube-Black Sea, Albert and Kiel canals, dug after 1318, are filled to the ground beside them.
- **The Nile's Damietta branch** (EA-0185; new worlds): the delta's eastern branch is a river from the split to the sea at every scale. At
  1:100 and 1:200 it was missing.
- **Streams of a new world's first session** (EA-0412): streams near story places are drawn as at every later start, not as if the ground
  there had not been levelled.
- **Loose ore in Earth's rocks lies under snow too** (EA-0343): the bits of ore on gneiss, schist, quartzite, dolostone and some granite and slate stayed bare spots in the
  snow, because they lacked the snow-covered form that game 1.23 gives its own.
- **Real ores from open maps alone** (EA-0437, EA-0438, decisions 0132 and 0134; new worlds):
  four geological maps whose makers forbid commercial use are out of the ore data. All known places stay. The ground between them
  is read from coarser maps in Africa and most of South America, so ores can lie elsewhere there. Belts such as the Copperbelt, Bolivia's tin
  and the Hoggar are filled by wider rules, and seven belts of Africa and Arabia by reasoned guesses.
- **Tin and bismuth in sandstone and shale, and less guessed tin ground where a region has none to show** (EA-0440, EA-0441, decision 0135; new worlds):
  Bolivia's tin now lies near the surface too, in the beds where it is really mined. Where a region is searched and tin was hardly found, its rock is no longer called likely, such as the granite of Patagonia.
- **Ores in all the rock that really holds them** (EA-0443, decision 0137; new worlds): alum, manganese and fluorite now also lie in volcanic rock, obsidian
  in rhyolite, weathered lead and zinc ores in granite, gneiss, schist and lava, brown iron ore in slate and schist, rubies in basalt. Before, the maps called such ground likely and nothing lay there. There is no more of them than before, only better spread.
- **Digging experience on Earth's own ground with XSkills** (EA-0389): Earth's own soils, gravels and peat now give the digging experience and extra drops the game's own soils give, with XSkills or its fork.
- **Worlds of test builds with older ores are refused** (EA-0438, decision 0133): a world with real ores rules 1 to 4 (4 were in 2.3.0-rc.1), or geology
  rules 6, needs files that are gone from Earth. It says so when it is opened, and is left unchanged. No released version made such a world.
- **Clay under clayey soils** (EA-0167, decision 0131; new worlds with
  ground columns): ground columns turn the game's own clay deposits off and lay clay only where water left it, so outside the
  old ice sheets a player could walk tens of kilometres to the first clay. Now, where the real soil is clayey (black cotton
  soils, the clay loams of loess and weathered rock, the red clays of the tropics), a block of raw clay lies right under the
  grass: blue, or red under red tropical soils. Worlds you already play keep their ground.
- **Players no longer get the world's generation seed** (SU-0017, decision 0130):
  game 1.23 keeps it for admins, but Earth sent it, and the sites of story places and of other mods' places, to everyone who joined. Land stays as it is. Earth's weather now
  follows the random number the game makes with each world, so a world you already play gets other rain and storms from this version on, in the same climate.
- **Grass is the game's own again** (EA-0423, decision 0129): Earth places plants, trees and
  grass when it makes land, and does nothing with them afterwards. With Earth alone you now see grass as in the game without Earth: its one
  season calendar for every place, no tall grass flattened by the winter's snow, no dry land greening after rain and withering again. New land is made as before.
  In worlds you already play, grass that Earth had flattened stays short until it is cut or grazed and grows back.
  The Seasons mod is to bring seasonal looks of its own. Earth no longer reads `earth-client.json`; you can delete it.
- **No American pines in the Sahel** (EA-0399): where no tree of the land could grow by the game's limits, Earth took the game's own choice, and
  that was the Rocky Mountains' bristlecone pine in the Sahel, Kenya and Rajasthan, or a mountain pine on Arctic tundra. Now such a tree never leaves its own land.
  The Sahel gets its umbrella thorn, which the game kept out as too dry; tundra and high mountains without a tree of their own stay bare. In new land, also in
  worlds you already play.
- **Dry land keeps its grass** (EA-0424): the game's soil slowly lost its grass, block by block, where the game's own rules would have placed
  less than Earth did. Near Tucson dozens of bare squares showed after about 130 days. Now soil keeps at least the grass it has, in
  worlds you already play too; blocks that are bare already stay so. The Seasons mod does the same itself.
- **The Edit button no longer crashes on an Earth world** (EA-0247): the game's Modify world screen read Earth's Start
  coordinates as JSON without escaping them, and Google Maps' degrees, minutes and seconds (`56°56'58.6"N`) crashed it.
  Earth now stores its own settings in a form that screen reads (`"` as `″`, `\` as `/`), and reads them the same; a world
  saved before opens in the Edit screen after its next start.
- **Why copied settings made a vanilla world** (EA-0248): the game's New world screen makes the world with the play style
  selected in its list, even when Earth's play style was chosen or Earth's settings were pasted under Customize. Such a
  world still keeps vanilla generation, but now says why in the log and in chat: select an Earth play style in the list
  first, then Customize.
- **Worlds made before Earth 2.0.0 are refused** (decision 0122,
  EA-0119): opening one stops with a message naming its version or its old rules, and the world is left as it was. The
  rules only those worlds used are gone from the code; every 2.x world generates exactly as before, except for the 1318 temperatures below (EA-0384).
- **`/earth tp` no longer stops the server for everyone** (EA-0426): where Earth had to lay out many small streams to find the
  ground to land on (5 to 10 seconds in the Amazon), every player stood still meanwhile. Now only the teleporting player waits.
- **Windmills turn** (EA-0428): the game's windmills are made for its own, stronger wind, and in Earth's real wind they
  needed a gale for full speed and stood nearly still most days. They now get their own reading of Earth's wind: by
  default a real 7 m/s at the sails (an open coast or ridge) gives full speed, and a calm day still turns them slowly. The
  wind for full speed is a new setting on the Earth tab (Weather · Windmills: wind for full speed: 3, 5, 7 or 10 m/s,
  or Real wind), also for worlds you already play (Modify world, or `/worldconfig earthWindmillWind`). Only windmills
  change; the weather, waves, trees and everything else keep the real wind.
- **Raspberry and edelweiss grow again** (EA-0348): a listed plant's own height limits and lowest fertility, tuned for the
  game's climate, give way to its climate on Earth, as its temperature and rain limits did. Running worlds get it on land
  nobody has visited yet.
- **Faster and lighter, with the same world** (EA-0413):
  - A world's later starts read its rivers back instead of laying them out again: on the author's PC about 20 seconds less at
    1:10 and 10 at 1:100. It takes up to 200 MB of disk for a world, at most 512 MB for all of them
    (decision 0067). A world's first start takes as long as before.
  - New land around the coasts and lakes of 1318, such as Rotterdam, is made about four times as fast.
  - At 1:25 and finer a server lets the small streams go that nobody has been near for a long time, instead of keeping all it ever made.
- **Willows still grow** (EA-0377): game 1.23.0-pre.4 took the willow out of its own world generation. Earth keeps it where
  willows are native, by water.
- **No weeping willows on dry hills** (EA-0434): the game's willow is a weeping willow, and Earth let it grow on any ground. On the dry hills of
  southern Spain nearly half the trees were willows. It now grows only by rivers and lakes and on wet ground, as white and bay willow do, and oak
  and pine take its place on the hills. With Wildcraft Trees nothing changes. Running worlds get it in new land; trees that stand stay.
- **Meadows full of grass** (EA-0363): meadows, prairie and burns have the tall grass of open land; they had the few short
  tufts of a dense forest's floor. Running worlds get it in new land.
- **Plants, animals and loot vessels are three choices** on the Earth tab (EA-0381): "Nature · Plants", "Nature · Animals" and
  "Nature · Seeds in loot vessels", each as around 1318 (the default) or vanilla, instead of one for plants and animals.
  Worlds already made keep their plants and animals; where the plants are as around 1318, a loot vessel broken from now on gives seeds of its land.
- **Rocks and ores are one choice** on the Earth tab (EA-0417, decision 0128): vanilla rock
  with the game's ores (the default), or regional rock or ground columns, each with the game's ores or the real distribution. The real
  distribution could be chosen on vanilla rock before, where it did nothing. The two older keys, `earthRocks` and `earthOreDeposits`, still work in a server's
  configuration; one that asks for real ores on vanilla rock is now told so in chat. Worlds already made don't change.
- **Africa has its herds** (EA-0385, decision 0125): where few kinds of
  animals live, each comes in more herds, so the savanna has more than twice as many. Predators are at most one for every five
  other animals, which thins them everywhere a little, and spotted hyenas come in packs of four to eight. Running worlds get it in new land.
- **Wild cabbage** (EA-0383): the game's cabbage, which the game never places, grows in small patches where gardens had it by 1318:
  Europe, the Mediterranean and the Near East. It gives seeds, no heads.
- **Loot vessels give seeds of their country's crops** (EA-0371): no pumpkin or potato from a vessel in Europe. Where Earth
  knows no crop, the game's usual seeds stay.
- **Flocks and Feverstone Wilds** (EA-0388): with Animals: As around 1318, the real animals of these two mods live in their own lands and waters:
  bison in North America, giraffes in Africa, carrion crows in western Europe and eastern Asia. Feverstone's griffons, golems and other monsters don't spawn by themselves then,
  and Flocks' birds only spawn in their lands: no flocks pass over or fly in to land, and its geese, ducks and herons come in spring and are gone after autumn.
- **America has its pines and oaks** (EA-0397): the game's pine, oak and willow stand for 53 American kinds, each in its own land, also with
  tree mods installed. They give way when a mod brings the real tree.
- **Slightly salty lakes are fresh water** (EA-0206, decision 0150; new worlds): Balkhash, Issyk-Kul, Qinghai, Texcoco, Turkana
  and some twenty others were sea water with sea plants and sea fish. They now have a lake's water, plants and fish. Very salty lakes, such as the Dead Sea and the Great Salt Lake, stay salt
  water in which nothing of the sea lives. The Caspian stays as the sea.
- **River fish by river basin** (EA-0350, EA-0205, decision 0151): the game's lake and river fish live where their kind, or its nearest relative,
  lived before people moved them, and no longer wherever the water is as warm as they like. Rivers that had none have fish now. Running worlds get it too.
- **Caribou, taruca, guemal and ostriches** (EA-0368, EA-0415): the three deer live above the trees too, as they do in reality, and ostriches in northern Nigeria. Running worlds get it too.
- **Animals on rainy coasts** (EA-0408): wolves, red foxes, brown bears, roe deer, lynx and many others were missing from the wettest coasts of cool lands,
  such as the western Highlands and western Norway. Too much rain now keeps an animal away in the tropics only. Running worlds get it too.
- **Plants, trees and animals live where nature puts them** (EA-0347,
  decision 0124): every species has its part of the world by natural regions, not
  by countries, and the climate of the places it was really found in. Rainforest trees stand on the rainy coasts, mountain trees on the mountains. No more ranges that end along a straight border, and no olives in the Sahara.
  The land animals of packs share the game's number of animals with its own. Elephants, rhinos, buffalo and wild cattle stay
  within a day's walk of water, and the forest elephant and forest buffalo in the rainforests and the country around them.
  Wild animals live where they would without people: aurochs across Europe, lions in the Balkans, bears and lynx in
  Britain, elephants in the Maghreb and southern China. Domestic animals stay where people kept them. Running worlds get it in
  new land.
- **Worlds made before Earth 2.1.0 get slightly colder** (EA-0384,
  decision 0087): they now use the temperatures of around 1318 too.
- **Mining Earth's own ores gives experience in XSkills** (EA-0387): chalcopyrite, pyrite, garnet and the others now count as the
  game's ores do, with XSkills or xSkills Fork installed. Running worlds get it too.

Starts, for new worlds:

- **A random start is never a desert** (EA-0362, decision 0037): it has
  enough rain for its warmth that plants grow there. The steppe, the Sahel and the tundra can still come; the Sahara, the
  Karakum and the Gobi cannot. Capitals and start coordinates can still be in a desert.

Rock, for new worlds with regional rock or ground columns:

- **Regional rock under the ice of Greenland and Antarctica** (geology rules 7, EA-0407, decision 0127), and on
  the few other lands whose rock nobody has mapped. It is plausible, not mapped: each piece copies mapped land with the same kind of crust. Islands without mapped rock, such as
  Kerguelen, Tahiti and Socotra, copy other islands. All other land keeps its rock.

Ores, for new worlds that choose them:

- **Real distribution of ores** (EA-0246, [rules](src/RealOres/README.md)): a choice under Rocks and ores, for worlds with regional rock
  or ground columns. More than 17,000 known places, such as Kiruna, Cornwall and the Ruhr, hold more ore than a group of players will dig. Elsewhere most
  ore is rarer than in vanilla and lies in the rock and the regions where nature makes it. Each of the 65 kinds of deposit has its own shape and
  depth. All chances and amounts can be changed in `ModConfig/earth.json` before a world is made. Other worlds keep their ores.
- **Ores in Greenland, Antarctica and on all islands** (EA-0407, decision 0127) in those worlds: known places such as
  Isua, Maarmorilik and Mount Ruker, and ores by chance as everywhere else. Most of the rock under the ice is unknown, so there the ores are plausible, not mapped. They lie in the rock, as deep below the ice as elsewhere below the ground.
  Both ice lands are rich: spots of ore are three times as common there (`chances.iceLands`).
  Small islands and coasts have as much ore as the same ground inland (EA-0419).
  Land that had ores on the maps before keeps them, but for three things: more ore beside the sea, some ore within about 40 km of an added island or of a changed known place, and ore under the ice
  caps of Canada's far north, which now lies as deep below the ice as elsewhere below the ground.
- **Salt domes where they are real** (EA-0392) in those worlds: round the Gulf of Mexico, northern Germany, the Zagros, the Caspian lowland and some
  40 other regions. Elsewhere salt lies in flat beds, about as much and as near as before.
- **Sulfur at active volcanoes** (EA-0395) in those worlds: every volcano that was active in the game's time has sulfur near the surface, such as
  Etna, Cotopaxi and Erta Ale. Left without are some 20 islands in the open sea where Earth has no land or no rock for it.
- **The prospecting pick reads through the ground** (EA-0223) in those worlds: it works on soil, sand, gravel and clay too.
- The new choice brings 157 ore blocks in rocks that had none of them, such as magnetite in granite and sulfur in tuff. In worlds with Earth's ore layers, also
  older ones, the pick may therefore read a little more of those ores; the ore in the ground does not change.

Lakes, for new worlds (lake rules 3); worlds made with 2.2.0 keep their lakes:

- **Lakes as deep as the sea** (EA-0228, decision 0111): a lake is as
  many blocks deep as a sea of its depth, at every scale, with shores at most half a block per block. Lakes Michigan,
  Huron and Ontario get ETOPO's measured beds (15 to 18 blocks instead of a flat few), and 114 more large lakes, among them
  Como, Maggiore, Great Slave and Onega, get their measured depths. A lake is always a block deeper than the river that
  carries its water, and the river's channel comes in without a wall. `lake-depths-2.bin` is in the mod.
- **Each lake of the coarse map at its own depth** (EA-0406, decision 0126):
  worlds with included or built-in heights made up every lake's bed from its width, and all worlds did so for salt lakes
  and lakes where rivers end. They now follow each lake's published average depth: at 1:100 Tanganyika is 23 blocks
  deep on average instead of 5, Issyk-Kul 18 instead of 4, Khanka 4 instead of 9. Where a lake is deepest is modelled, so
  the deepest points of very deep lakes fall short of the real ones. Broad shallow lakes stay a block deeper than their
  river (Winnipeg 9, Erie 10). Rock layers no longer sag under big lakes (14 blocks at Victoria, 48 at Baikal). Shores stay where they
  were. New worlds only.
- **Rivers at the levels of their lakes** (EA-0229, decision 0113):
  a river running through a lake now takes the level of the lake the world draws, not the river data's, which was off by
  more than 1.5 m at 26,909 places and by up to 254 m. The Adda at Lecco no longer stands above Lake Como and Lago di
  Garlate and pours into both, and the rivers above lakes held too high come down with them. `lake-course-levels-1.bin`
  (291 kB) is in the mod.

Roads, for new worlds (roads rules 2, decision 0110):

- **Roads of 1318** (EA-0201 to EA-0240): the roads and tracks in use around 1318, laid at the end of the terrain pass as
  vanilla's stone path (main roads 4 blocks wide, the rest 3), level across, stepped where steep, coming down to the
  water at a ford with the stream keeping its own bed (no stone path in water, EA-0252), and stone bridges of the local rock where the record has a crossing. They join the places of 1318 by level:
  regional centres about 400 km apart, joined at every scale, and towns about 200 and 100 km apart on and between those
  roads; in Europe from its recorded roads (Itiner-e, Viabundus, the Gough Map, al-Thurayya, OpenHistoricalMap), elsewhere
  where a route of the time is recorded, in Africa and North America as tracks. China and India had dense roads, so there
  neighbouring towns are joined as in Europe too, and India, Burma, Siam and China are linked by the recorded ways between them (EA-0239, EA-0403).
  Deserts are crossed only on known trade routes (EA-0402). "Roads of 1318" on the Earth tab, on by default, turns them off; Road density (25 to 100 %) sets how close the
  places are kept. A Roman bridge that no longer stood in 1318, as at Cologne, is not laid: the road ends on both banks (EA-0352).
  The roads run along the rivers' new bends, not into them (EA-0493, decision 0163).
  The road file, `roads-1318-world-23.bin` (2.4 MB), is not in the data release yet: a new world finds
  it in ModData/earth/data, else it has no roads and the log says so.

Forests, for new worlds with Earth's biomes (forest rules 1, EA-0231, decision 0112);
worlds made before keep 2.2.0's forest:

- **Forest from nature alone**: five centuries after people vanished the land that grows trees is closed forest at
  vanilla's densest, without vanilla's forest noise and without the farmland of 1318. Open land comes from what keeps it
  open without people: meadows on floodplains and along brooks' valley floors, meadows wild grazers keep on the low
  ground by the water (up to a height above the water the land drains to, larger where herds gather, groves on rises and
  poor soil) and along the old roads, steppe with groves where fire keeps grassland open, and natural fire by how dry the
  forest gets in summer: burns stretched by the summer wind and stopped by rivers and lakes, young thickets after crown
  fires, stands thinned by ground fires. Patches are sized in blocks, so they read at 1:25 as at 1:100.
- **Earth tab**: Meadows along rivers, Meadow fill height (0-20 m, default 10), Meadow range (40-320 blocks or
  unlimited, default 80), Meadows along roads (in worlds with roads), Forest fires, and Height to first branches (forest
  trees clear of leaves to 40 % of their height by default, so you pass below full crowns).
- **Forest pattern** on the Earth tab: `nature` (the default) or `vanilla`, vanilla's own forest noise as the pattern of
  forest and clearings, as dense as vanilla's densest where the climate grows full forest and none in desert or tundra,
  with Earth's regional trees, their sizes and the height to first branches.
- **Crops, fruit trees and grazing animals in the open land** (EA-0345): plants and animals with a forest limit look at the
  trees that stand there. Wild crops, berries, meadow flowers, fruit trees and grazers come in meadows, steppe and burns,
  ferns and forest animals under the closed forest.
- **Vanilla's land animals where they belong** (EA-0346, decision 0123):
  inside its range of about 1318 an animal now lives wherever the ground's climate and the country suit it (open land, the
  forest's edge, forest): moose in Latvia, wolves and horses on the steppe. The game's own temperature, rain, height and
  forest limits, which kept most of them out, no longer count for them. There are as many animals per area as in the game's
  own temperate land, shared among more kinds: each has territories of 512 blocks, so the animals change as you travel.
  Lions, leopards, tigers, jaguars, snow leopards, cheetahs, pumas, striped hyenas, horses and dromedaries have ranges too. `/earth where` and `/earth fauna`
  name the animals of the ground you stand on. Running worlds get it in new chunks and in later spawning.
- **Maps read the forest as it is placed**: `TerrainModel.ForestMapValue`, `TreeKeep`, `TreeKeepExpected` and
  `ForestIdentity` for World Map's forest prediction (WM-0063); `/earth forest` tells what decided a place.

Rocks, ground and ores, for new worlds (geology rules 5, bauxite rules 1, deep ocean rules 1, ground rules 3, deposit set
2); worlds made with 2.2.0 keep theirs:

- **Bauxite at its real deposits** (EA-0244, decision 0119,
  first 0114): regional-rock
  and ground-column worlds have only the 43 real bauxite deposits, Weipa, Boké,
  Trombetas, Jamaica, the Darling Range, Les Baux, Parnassos, Bakony and the others, each at its real place and size;
  Earth's refractory recipes (fire clay, kyanite, sillimanite and andalusite in bauxite's place) come with it. A server's
  `earthOreDeposits` `"vanilla"` keeps the game's bauxite layers, now under ground columns too.
- **The ophiolites back** (EA-0243, decision 0118): Troodos, the
  Massif du Sud, Vourinos, Kempirsai and the Bay of Islands are pillow lavas, gabbro and peridotite again, not granite or
  sediment.
- **Sand, andalusite, malachite, tuff** (decision 0120):
  the game's sand, gravel, beach and lake-bed layers on gneiss, schist, dolostone, marble and tuff (EA-0190); andalusite
  only in metamorphic belts (EA-0242); malachite also in sandstone, shale, conglomerate, granite and andesite, new ore
  blocks (EA-0189); tuff at the surface of volcanic tuff country, Cappadocia, the Taupo plateau, the Atacama (EA-0205).
- **One rock under the deep ocean** (EA-0182, decision 0117): below
  a seabed 200 m down, oceanic basalt (or the place's regional rock) from the mantle up, no layers; saves are smaller.
- **Bog iron** (EA-0180, decision 0115): Earth's bog peat drops a piece of
  limonite, and worlds without ground columns get it in the game's peat.
- **Ground columns 3** (under Rocks and ores, back on the screen for testing, 0116;
  decision 0121): the ground as events in time order: beds under
  their water, ice-lake and sea clay below the highest shoreline, frozen placers on permafrost rivers, peat from the real
  peatlands, the ice limits of the mountains, Patagonia and Tasmania. Its four small data sets are in the mod. A bog's
  peat is always its surface: at 1:25 thin ground had left four bogs in ten as bare sand (EA-0253).
- The ore data released worlds read is pinned, each world reading its own catalogue version (EA-0166).

## 2.2.0 (21 November 2026)

New worlds get their lakes and rivers on GLO-90's own grid, streams at 1:25 and 1:10, lakes at their real depths and
the lakes of 1318, soil from the real soil map, the game's rocks and ores below the real ground, and a finer map for
regional rock. Fish come to lakes and rivers above sea level, and `/earth tp` waits its turn, in every world. Worlds made
with 2.0 and 2.1 keep their terrain; a world made with 2.2.0 needs 2.2.0 or newer (older versions refuse it, "saved by a
newer Earth", and leave it unchanged). Tested as 2.2.0-rc.1 to rc.16.

Water, for new worlds:

- **Water on GLO-90's own grid** (EA-0148, decision 0092): lake and
  river shores no longer sit half a height cell (5-14 blocks at 1:10) south-east of the land they belong to. The water
  files are baked again on GLO-90's grid: `lakes-glo90-5.bin`, `rivers-outline-glo90-5.bin`, `rivers-flow-glo90-2.bin`
  and `dams-glo90-4.bin` beside the GLO-90 heights, `rivers-glo90-snap-3.bin` and `rivers-glo90-arms-3.bin` in the data
  store.
- **Rivers end at the sea** (EA-0160, decision 0093): no more straight
  walled trenches where a river's course ran on over the headlands of a fjord coast.
- **Streams at 1:25 and 1:10** (EA-0131, decision 0061): the
  streams from 1 m³/s up to the rivers' 20 m³/s, one block wide, in their real valleys, stepping down in single steps
  and small falls with a plunge pool, joining the rivers, lakes and the sea. A stream leaving a lake starts at the lake's
  level; two streams join where they first meet; very steep ones come down their cliffs in falls instead of trenches.
  Summer-dry streams are left out, frozen northern ones kept, and banks keep the land's own grass or soil. The streams
  layer (`streams-glo90-1.bin`, 65 MB) is fetched with the GLO-90 heights; `StreamsLayer` in `earth.json` turns it off.
- **Smallest stream** on the Earth tab, 1 to 100 m³/s (EA-0179, EA-0200,
  decision 0098). At 1:25 and finer the play styles set 1, every
  stream down to the smallest brooks; a higher value leaves out the smaller headwaters (every stream left still reaches
  its river), 20 or more the whole streams layer. At 1:50 and coarser it is the smallest river drawn, as a one-block
  stream up to 100 m³/s (values under 20 act as 20): the play styles set 40 at 1:50 and 100 at 1:100 and 1:200, rivers
  only.
- **River width** on the Earth tab (EA-0159, decision 0095), 50 to 1000 %
  of the rivers' width at 1:10. The play styles set 100 % at 1:10, 200 % at 1:25, 300 % at 1:50, 500 % at 1:100 and
  700 % at 1:200. At 1:10 rivers are as in 2.1; coarser maps draw broad rivers much narrower than 2.1 did (the Daugava
  at Riga at 1:25: 46 → 27 blocks).
- **Rivers and streams by scale at 1:50 and coarser** (EA-0179, decision 0098): a river from 100 m³/s, a one-block
  stream from Smallest stream up to that, nothing smaller; the water mask's thin loose water only along a drawn river
  or stream, so small tributaries no longer show as broken dashes. A river losing water to dry land (the Darling below
  Wilcannia) stays a river to its end; a river starts from a one-block head stream, the last 10 km of its biggest
  inflow, instead of out of nothing at full width; a one-block stream in a steep valley steps down instead of standing
  on built-up banks.
- **The Atchafalaya** (decision 0013, delta rules 2): at Old
  River it takes 30 % of the Mississippi's and the Red River's water (about 6,500 m³/s) to Atchafalaya Bay. Before, it
  was a small stream.
- **Lakes at their real depths, without river trenches in their beds** (EA-0183, EA-0184,
  decision 0100): a river no longer cuts its channel into
  the bed of a lake it flows through (Lake Geneva had a walled trench forking in a Y near Lausanne), and each lake takes
  its real mean depth from HydroLAKES, a small file inside the mod. Before, nearly every lake was 25-45 m deep, 3 blocks
  at 1:10; Lake Geneva now averages 162 m (real 156), 15 blocks at 1:10, Constance 96 m (94), Ladoga 54 m (48), Peipus
  8 m (7) and Pielinen 10 m (10). Baikal and the Great Lakes keep ETOPO's measured beds. Water plants are the game's own,
  so in a deep lake they keep to the shallow shelf.
- **The lakes of 1318** (EA-0124, decision 0107): lakes people drained or
  emptied after 1318 are back: Texcoco and the Valley of Mexico's other lakes at their old levels (Tenochtitlan's island
  as lake), Fucino, Copais, Karla, Amik, Hachirōgata, Antela, Hula and Ogura-ike, and the Fens' Whittlesey and Stretham
  meres. The Aral Sea stands at 29 m, its 14th-century low, the western basin full and a lagoon in the eastern basin,
  which the Amu Darya reaches (before, the whole Aral at its 1960 level). The Salton Sea, filled in 1905, is dry. Every
  human work Earth undoes or keeps is listed, with its source, in [the ledger](docs/works-1318-ledger.md).

Every world:

- **Fish in lakes and rivers above sea level** (EA-0178,
  decision 0096): vanilla lets a fish spawn only at
  or below sea level, which left Earth's real lakes and rivers without fish (none in Lakes Geneva, Pielinen, Great Bear
  or Baikal, the Danube at Vienna or the Daugava at Daugavpils). Fish and other water animals (Fauna of the Stone Age's
  river dolphins and sirenians too) now spawn by their depth below their own water's surface, with vanilla's depth
  bands. The sea and water at sea level are unchanged. Saved worlds too: new chunks get fish when they are made, the
  rest as fish spawn.
- **`/earth tp` waits for its land through the game's ordinary loading queue** (SU-0010), one teleport at a time, and
  says when others are waiting ahead ("1 other teleport waiting"). A busy 1:10 server no longer stops with "Server
  autosave failure" while players teleport.
- **"Earth cannot generate this world … without Earth's terrain" names the mod** (EA-0162,
  decision 0094) that keeps Earth's terrain out, and the handler
  it put in the terrain pass. A mod that previews far terrain on chunks of its own no longer stops an Earth world; Earth
  leaves those chunks alone and says so once.
- **Faster and leaner at 1:10** (EA-0193, EA-0194): the GLO-90 tile cache grows when it is too small (the log's last
  line counts the tiles read), and after World Map charts the whole world the server holds about 51 MB more instead of
  about 1 GB.

Ground, for new worlds:

- **Terrain · Soil** (EA-0199, decision 0105), three choices.
  **Earth soil, realistic tiers** (the default): the real soil class of each place (SoilGrids) in five tiers, from barren
  on the poorest soils (thin soil on rock, sands, peat, salt and gypsum soils, tropical laterites) to black earth on the
  steppes' Chernozems; podzols are low. **Earth soil, vanilla tiers**: the same map in the game's barren, low, medium and
  high fertility soils. **Climate only**: the soil from rain and warmth, as 2.1 made it. With either Earth soil, desert
  land has topsoil only where a river floods it (the Nile, Mesopotamia), ground above the tree line is barren, and the
  forest floor drops the soil beneath it. A world with Earth soil fetches the 21 MB soil map once. The rocks underneath
  don't change.
- **The game's rocks and ores follow the real ground** (the default rock layers; decisions
  0097 and
  0099): vanilla's rock layers and ore deposits lie
  below the local ground instead of sea level, so a plateau has a lowland's layers and ores within reach (iron, coal and
  the rest under Addis Ababa, Mexico City or Lhasa) and sediments on top instead of bare deep rock. Tall worlds get
  vanilla's layer thicknesses and ore amounts, no longer stretched with the world's height.
- **Regional rock** (Rocks and ground: "Regional rock regions only"): geology rules 3
  (decision 0101) give ophiolites, layered intrusions, ocean islands and
  granite districts their real rock, flood basalts on granite, the rock beneath sediment-covered land, and gypsum and
  rock salt in evaporite regions; geology rules 4 (decision 0106)
  take the rock type from a 30″ map (about 0.9 km) of full-resolution GLiM and Macrostrat's national maps instead of
  0.5° cells, with 18 new rock recipes (pure limestone and dolomite, marble in schist, coal measures, iron formations
  among them) and drawn outlines for the Copperbelt, Tsumeb and Carrara. The map (45 MB) is fetched when such a world
  starts. **Galena and its silver in crystalline rock** (decision 0102):
  lead and silver in granite, slate, phyllite, gneiss and schist, as at Freiberg, Kongsberg, the Harz and Cornwall.
- **Ground columns and Earth's ore maps are off the world creation screen** (EA-0197,
  decision 0104; they need more work): Rocks and
  ground offers the game's rock layers (the default) and the real rock regions; Ground depth is gone; Ores has one
  value, the game's deposits below the real ground plus Earth's gems and ores. A world config's `groundcolumns`, `maps`
  or old `earthOres` key gives its rock choice only. For development, `earth.json`'s `ExperimentalGroundColumns` and
  `ExperimentalOreMaps` (off) still give them; `GroundColumnsPrototype` is no longer read. Worlds made with ground
  columns or ore maps keep them.
- **Summit height correction is off the Earth tab** (EA-0204,
  decision 0039): new worlds correct listed peaks from 3,000 m as
  before; a world configuration's value still counts.

Data:

- **A new world stops when a data file it needs can't be had** (EA-0191,
  decision 0103): missing from the release, an older copy
  in the store, no data release set. Before, the world went without it for good with a line in the log; now it stops
  before generating anything with a message naming the file, why, where to put it and how to make the world without it.
  A world an earlier version already marked as going without a file keeps working and says so in chat when it opens.
- **New data files:** `streams-glo90-1.bin` and the GLO-90 water files above on `egl-v1`, `rivers-glo90-snap-3.bin` and
  `rivers-glo90-arms-3.bin` on `ed-v1`, the soil and rock maps on `egts-v1`. The first start's data store is about
  300 MB (was 290).

## 2.1.4 (17 November 2026)

Earth knows the current versions of the Fauna of the Stone Age and Floral Zones packs, and Moschidae's musk deer
live in their real ranges.

- **Fauna of the Stone Age and Floral Zones at their current versions** (EA-0156,
  decision 0054): Earth now knows the newest 1.22 releases of the
  twenty Fauna of the Stone Age packs and the eight Floral Zones packs, so their "newer than reviewed" warnings are
  gone. **Moschidae** (musk deer) is supported: the Siberian musk deer lives from the Altai and Mongolia to Yakutia,
  Sakhalin and Korea, the Kashmir musk deer in the western Himalaya and Hindu Kush, the black musk deer in the eastern
  Himalaya, the dwarf musk deer in southern China and the Anhui musk deer in the Dabie mountains. Bovinae's new
  **steppe bison** died out long before 1318, so it spawns only with *Include extinct animals*, on the old mammoth
  steppe from Spain and Britain to Siberia, Alaska and Yukon. Caninae's **domestic dog** is given the range where people
  kept dogs around 1318, like the farm animals gone wild (its pack doesn't spawn dogs in the wild yet; puppies still
  come from traders). The Floral Zones updates add no new wild plants: every plant keeps its range. Worlds already made
  get the new animals' ranges for later spawns; their terrain doesn't change.

## 2.1.3 (17 November 2026)

Earth's grass seasons use 1 colour map instead of 7, and step aside past the game's limit of 40: the crash on joining
with many plant mods. New worlds no longer draw a reservoir or lake at a neighbouring lake's level: the river near
Joensuu runs in its valley again.

- **No crash joining a world with many colour maps** (decision 0091,
  EA-0154): the game holds at most 40 colour maps, and Earth's 7 grass season maps with vanilla's 26 and those of flora
  mods such as Wildcraft Trees and Wildcraft Fruit could pass that, crashing the game while it joined a world. Earth's
  seven grass calendars are now one colour map, so Earth takes 1 of the 40 places instead of 7; the grass looks the same.
  Where even that would pass 40, Earth's map stays out and the grass follows the game's own seasons instead of each
  place's (its wet and dry seasons stay); the log says so and how many maps the other mods use. If the other mods alone
  have more than 40, the game still can't load them, and the log names the mods that add the most.
- **Each lake at its own level, and reservoirs joined to a lake left out** (lake outlines rules 4,
  decision 0090, EA-0150): in new worlds on full GLO-90 heights,
  water the water mask happens to connect, such as a lake, the river below it and a reservoir further down, is no longer
  one lake at the level of its largest part. Before, the Pielisjoki's Kuurna reservoir near Joensuu was drawn at
  Pielinen's level, 10 m above its own water, and in tall worlds the river ran below it in a straight trench with walls
  several blocks high; Cross Lake on the Nelson stood at Lake Winnipeg's level. Each part now sits at its own level, and
  a modern reservoir among them is left out, as other reservoirs already were. New worlds download `lakes-glo90-4.bin`
  (57 MB) instead of `lakes-glo90-3.bin`. Worlds made before keep their lakes.

## 2.1.2 (16 November 2026)

- **The Mod DB couldn't read Earth's world options** (decision 0089):
  the World height slider carried two settings the game reads but the Mod DB's checker refuses, so the 2.1.1 file was
  turned down on upload. The World height slider now runs from 256 to 1024 blocks in steps of 64 (384 by default, as
  before). Its old 0 ("World Height at the top") is gone from the slider; a server config can still give 0. Worlds keep
  their height, and the terrain is the same as 2.1.1's.

## 2.1.1 (16 November 2026)

- **Lakes meet across the whole degrees** (lake outlines rules 3, decision 0088,
  EA-0147): in new worlds on full GLO-90 heights a lake that crosses a whole degree of latitude or longitude no longer
  steps or narrows along it. Before, each 1° square's lakes were outlined on their own, so the two pieces of a lake met
  the line at different points: at 1:10 a straight shore piece of about 9 to 19 blocks on the line at each side of the
  lake, and a notch where the pieces met (Tamula and the lakes near Mikkeli on 27°E). The lakes, their levels and
  everything else stay as they were; where the water mask itself has a shore running along the line, it stays there.
  New worlds download `lakes-glo90-3.bin` (58 MB) instead of `lakes-glo90-2.bin`. Worlds made before keep their lakes.

## 2.1.0 (16 November 2026)

New worlds get each place's real temperatures month by month and hour by hour, and the climate as it was around 1318
(decisions 0086 and
0087). Worlds made with 2.0 keep their temperatures unless you opt in.

- **Each place's own year.** A new world reads every place's real mean temperature for each month (climate records on
  a grid of about 3.7 km) and runs a smooth curve through the twelve months. The seasons no longer follow one shape
  everywhere: Mumbai is hottest in May, before the monsoon, Delhi in June, Tokyo and Lisbon in August, San Francisco in
  September, and the tropics swing only a little. At 47 weather stations the monthly temperatures are now off by
  0.8 °C on average (2.0: 2.0 °C), and the warmest month is right at 40 of them (2.0: 30).
- **Day and night.** Each place has its real day-night range for the month: 15 °C and more in a desert, a few degrees
  on a cloudy coast or in a northern winter, instead of the game's one rule. The day follows the sun: coldest just after
  sunrise, warmest about two hours after noon, so long summer days and short winter days have their real shape, and
  the polar day and night swing gently.
- **Warm and cold spells** are as large as each place's real day-to-day swings at that time of year: small in the
  tropics, several degrees in a continental winter. The game's two world-wide random temperature swings (the same
  everywhere at once) are gone from these worlds.
- **The climate as around 1318.** A new world's temperatures, and everything they decide when the world is made (snow,
  crops, vegetation, tree lines, forests), are those of the early 1300s, before the modern warming and early in the
  Little Ice Age: about 0.5 °C colder over the globe, 1 °C in western Europe and the Alps, 1.4 °C in Moscow (2 °C in
  its winter), almost 2 °C in the Arctic; Greenland's Norse settlements keep their summers.
- **Data:** a server (or a single-player game) downloads the monthly temperatures once, about 58 MB, at the first
  start of a world that uses them. A game client downloads nothing: the server sends each player the land around them.
  Without the file (offline) the world plays with 2.0's temperatures that session and fetches it at a later start.
- **Worlds made with 2.0** keep 2.0's temperatures. To give one the new months, days and spells, set
  `UpgradeExistingWorldSeasons` to `true` in `earth.json` once and start that world. Nothing generated changes: its
  land and climate map stay 2.0's (today's climate), while the shape of its year is that of 1318 (its winter about a
  degree colder against its yearly mean in Moscow, more in the Arctic).
- `RealSeasons: false` in `earth.json` now gives vanilla's seasons and day-night swing in every world.
- `/earthweather` shows how the temperature here is made up: the month's curve, the day-night range and the hour's
  place in it, sunrise and sunset, the day-to-day spread and the spell now.

## 2.0.3 (15 November 2026)

- **Start and Start coordinates are on the game's Player spawn and death tab**, below Starting climate, which a random
  start uses; the separate Earth start tab is gone (decision 0085).
  They are named Earth · Start and Earth · Start coordinates. The game's text field draws outside a list that scrolls,
  so it stays off the long Earth tab, which now scrolls cleanly. The keys and values are the same, so world
  configurations and saved worlds are unchanged.
- Start's description points to Starting climate instead of a "Spawn & Death tab"; the play styles' texts say where the
  start is.

## 2.0.2 (15 November 2026)

- **A new world whose first start stopped opens again** with Astra Terra for Earth. 2.0.1's morning start moved a new
  world's clock back for a spawn east of longitude 0, and the game's rift weather then failed the start of a world whose
  first start had stopped before it ran (Cancel while downloading before the world starts, a missing download, a
  refused start): every later start failed the same way. The clock now only moves forward, by less than a day, and the
  spawn still starts at 08:00 local. Worlds that started fine are unchanged.

## 2.0.1 (15 November 2026)

The world creation screen as the author asked after 2.0.0 (decision 0084),
a choice to download the GLO-90 heights before a world starts, and a fix from the 2.0.1 playtest. Saved worlds are
unchanged.

- **Rocks and ground: vanilla by default**, in every Earth play style. Ground columns and regional rocks are still
  there to choose. With vanilla rocks, Hydrate or Diedrate keeps its own aquifers.
- **Rain frequency and storm frequency are off the screen.** Admins still set them: in earth.json (`RainFrequency`,
  `StormFrequency`, for every new world) or in a world's own configuration before it is made, as a string
  (`"earthRainFrequency": "2"`).
- **One switch for the Suez and Panama canals** instead of two. Worlds made before keep theirs; a server's world
  configuration that still names one of the two old keys (`earthSuezCanal`, `earthPanamaCanal`) gets that canal.
- **Start coordinates can be pasted from Google Maps**: the numbers it shows for a clicked place, degrees, minutes and
  seconds, or the map's link. Coordinates that can't be read give a random start and, for the host or the server's
  admins, a chat line saying why and what works, instead of a line in the server log only.
- Start and Start coordinates stay on their own Earth start tab: the game's text field draws outside a list that
  scrolls, which the Earth tab does.
- **GLO-90 land heights: "Download all before the world starts (GitHub, 8.6 GB)"**, a fourth choice
  (decision 0051, EA-0133). A new single-player world waits on its
  loading screen while every square comes from Earth's data release, with the progress there; Cancel goes back to the
  menu, and the world then plays while the rest downloads. "Download all" (play while it downloads) stays the default.
  A dedicated server downloads while it runs.
- **Ores: "Vanilla ore deposits, plus Earth's gems and ores"**: the option's name and text now say what it places
  (EA-0138). Earth's gems (beryl, corundum, garnet, spinel, topaz, tourmaline) and the ores the game doesn't place
  (such as chalcopyrite, tetrahedrite, wolframite and wulfenite) were always added by the game's own deposit rules;
  nothing generates differently.
- **A new world starts in the morning at its spawn** (the author, from the playtest). With Astra Terra for Earth, whose
  sun follows the meridians, a start far from longitude 0 began at night: the game's start hour is the same clock
  everywhere. The new world's clock now moves once, at most half a day, so the spawn's local time is the game's start
  hour (08:00), in single player and on a dedicated server. Without Astra Terra the sky keeps one clock and nothing
  changes; saved worlds keep their time.
- **The prospecting pick reads Earth's rock blocks** (from the playtest): marl, calcrete, gypcrete, saltcrust and hard
  laterite are propickable like vanilla's rock, so the pick gives readings on them (before, none at all where they make the ground,
  as on Latvia's Devonian marl with ground columns). Already generated worlds read them too.

## 2.0.0 (15 November 2026)

Earth 2.0 is one mod and makes new worlds. It sums up everything since 1.0.2.

### Install and compatibility

- **One mod** (decision 0066): Earth Terrain Data, Earth Water Data
  and the test builds' height, water-fix and ground packs are no longer needed. If they are still installed, Earth
  copies its files from them instead of downloading them.
- The zip carries Earth's large config JSON brotli-packed and unpacks it when the game loads assets, which leaves room
  for the habitat steps (decision 0081).
- The client climate files (`climate.bin` and its fixes 1 and 2, `temperature.bin`, `rain.bin`, `aridity.bin`,
  `weather.bin`) put a spatial predictor in front of their compression
  (decision 0082, EA-0077): the same values to the bit, about 10 MB
  less of the zip. Worlds generate and their weather runs as before; each world's model cache is rebuilt once.
- **Needs** Vintage Story 1.22, Cylinder World 1.1.0 or newer (with 1.0.4 a new world whose first start stopped was
  taken for an existing one on the next; EA-0096) and Hydrology 0.6.2 or newer: its river query version 3 gives new worlds the calm rivers, and older
  Hydrology could let a water source spilled into the sea make the sea climb and flood the map.
- **Hydrate or Diedrate** (decision 0059): with HoD 2.5.8
  installed, a new world with Earth's own rock and ground gets HoD's aquifers from Earth's water table. With vanilla rock
  and ground, or vanilla biomes, Earth leaves HoD alone and HoD makes its own aquifers with its own defaults (the author,
  15 November 2026).
- **Data from GitHub:** the first start of a server (or a single-player game) downloads Earth's data once per computer
  into `VintagestoryData/ModData/earth` and checks every file: about 290 MB from
  [earth-data](https://github.com/Temporal-Poets-Society/earth-data) (`ed-v1`), about 170 MB of 30″ ground sets from
  [earth-ground](https://github.com/Temporal-Poets-Society/earth-ground) (`egts-v1`) for worlds with ground columns,
  and the GLO-90 land heights from [earth-glo90](https://github.com/Temporal-Poets-Society/earth-glo90) (`egl-v1`). A
  game client downloads nothing. Without internet the files can be put there by hand; a server that can't get them
  stops and says which are missing.
- **New worlds:** worlds from Earth versions before 2.0.0 (0.x, 1.x and the release candidates) are not supported:
  start a new world. From 2.0.0 on, saves are kept working.
- **Worlds from a newer Earth:** from this version a world that a newer Earth saved (a rules number above this build's,
  or settings this build doesn't know) is refused with one line, unchanged. Earlier versions (1.0.x, and the 2.0 test
  builds before this check) don't look: don't open a world in an older Earth than the one that last saved it, or its
  new chunks get the older rules for good (S-L3 of the code review of 14 November 2026).
- **For game updates:** every Harmony patch and non-public game member Earth uses goes through one table
  (`PatchVanilla`, 46 features). If a game update removes or changes one, Earth logs one line naming the game version
  and the feature. A world whose saved rules use a part of generation that is off then (that hook, a competing mod, a
  missing file) stops before its first chunk and names it (decision 0083);
  `AcceptMissingFeatures` in earth.json lets an owner generate without it. If Earth's own terrain can't hook in, Earth
  refuses the world instead of making half-Earth chunks.
- **Maps see the craters** (decision 0079, EA-0071): maps can
  read `TerrainModel.GetSurfaceColumn`, the terrain column with the summit craters and lava lakes that a later step
  carves, so World Map (0.5.3-rc.4 and later) draws them; before, every predicted view showed the cones uncarved. A map
  never plans a volcano from built-in heights. Maps can also read `TerrainModel.GrassSeasonAt`, a place's grass season
  map and its wet and dry seasons, so World Map's far view (0.5.3-rc.5 and later) colours grass as the client does.
  Generation is unchanged.
- **What other mods read from Earth is pinned** (EA-0132): docs/REFLECTION-SURFACE.md lists
  every member World Map, Hydrology and Cylinder World read by reflection, and a test checks each the way its mod looks
  it up, so a renamed or changed member fails Earth's tests instead of those mods in a world.

### World size and heights

- **One play style per scale:** Earth · 1:200, 1:100 (the default), 1:50, 1:25 and 1:10, and 1:5 on the Earth tab,
  each with the world size, height and mountain curve for its scale
  (decision 0068). The world is as long east-west as the Equator at that
  scale (Cylinder World's ring) plus 16 384 blocks of hidden seam ocean beyond each end, and pole to pole north-south:
  1:10 is 4 040 704 × 2 003 968 blocks, 1:5 8 047 616 × 4 007 424.
- A world saves its own equator-to-pole distance as `polarEquatorDistance` (about 10,000 km over its scale), so Rough
  Seas' metres per block and anything else that reads it match the map
  (decision 0072).
- **Copernicus GLO-90 land heights** at every scale, with coast, lake and river outlines drawn on them.

### Rivers, lakes and coasts as of 1318

- **Rivers on the real channel** (decision 0063): rivers follow
  the satellite water mask's river water.
- **Flow** (decision 0069): the mask's river water
  flows as solved on it (`rivers-flow-glo90-1.bin`). Dead-end arms and backwaters are still water, the current turns
  smoothly, and a mouth reach follows its own water to its own mouth.
- **One bed** (decision 0073, channel rules 4):
  wide river water is one bed, without pits, raised patches, straight edges, rings or grooves where the mask, the
  course and lakes meet; small pools in a river join it; side channels around islands stay open; channel sides are no
  steeper than 2 blocks a block; water is still or flowing reach by reach, so nothing flows into a dead end and lakes
  don't flow out like rivers.
- **One width** (decision 0074, channel rules 5): a
  river keeps one width along it instead of the mask's chains of ponds (the Lielupe, the Oder). Real wide reaches, side
  arms, backwaters, lakes and rivers wider than about 450 m stay as the mask has them.
- **River mouths** (decision 0071): no dredged ship channel
  out to sea where the coasts come from outlines (1:100 and finer); a river's bed and the sea floor meet as one bed.
- **Dry rivers:** a river is dry in a hot desert only where GIRES (Messager et al. 2021) has it stopping 30 days a year
  or more (`rivers-nonperennial-2.bin`, in the mod).
- **Fish in rivers:** an asset patch (`assets/earth/patches/fish-rivers.json`) lets vanilla's freshwater fish spawn in
  flowing water and rapids too; before, rivers had none.
- **Reservoirs:** Global Dam Watch's reservoirs that HydroLAKES lacks are left out too (7,233 more; dam rules 3).
- **Works after 1318 undone:** 26 canals are land again (the Kiel Canal, the North Sea Canal, the Karakum and others,
  from OpenStreetMap's outlines; works rules 2), and Maasvlakte 2 is sea again; the Corinth, White Sea–Baltic and
  Ismailia canals are undone, the Nieuwe Waterweg is kept (it follows open water of 1250); the sea over Rotterdam's
  port has no ridges along today's moles (works rules 3 and 4). Natural lakes and rivers along the canals stay.
- **Beaches** (decision 0070): the sea's and big lakes'
  shores are a beach strip of real width at any height (sand about 40 m, gravel 20 m, rock 8 m). Its material is
  OpenStreetMap's where it has a beach there (`shores-osm-1.bin`), else the coast's own ground. No grass or land plants
  grow on it.
- **Shores:** no trees or shrubs on beaches, on a low coast's first 40 m, a river's low bank or a lake's sedge shore; no
  trees on the next 60 m of a coast, and the forest thins in beyond; steep scoured rocky coasts (Bergen) are bare rock
  (shore rules 3).

### Ground, climate and nature

- **Trees by site** (decision 0080, site rules 1, new worlds): in Europe the
  tree and shrub mix follows each place's own wetness (from the water table) and soil richness and pH (from the ground
  columns): pine and birch on raised bogs and dry heath, alder in wet hollows, beech, oak, ash and lime on fresh rich
  ground. Everywhere, trees grow smaller on poor, dry or waterlogged ground.
- Ground columns from real soil and geology (the default), a rock floor, soil by aridity, biomes, alpine turf and arid
  floodplains.
- Earth's ore maps put ores at their real size in their ground layers (experimental, on the Earth tab; the default ores
  are vanilla's). Fire clay is no longer put back under coal (ore layers v2), and the Urals' and Kondyor's platinum
  placers place ore in their valleys (ore rules v5).
- **Terra rossa only on warm karst** (decision 0076,
  ground rules 2): karst cooler than a yearly mean of 12 °C has rendzina on limestone rubble, and vanilla's bauxite
  layers become the region's own rock under either ore choice, so there is no orange clay or bauxite high in the Alps. **Loose flint in the glaciated north and chert on karst** (ore layers v3): flint
  lies on till, outwash, river beds and gravel shores of the old ice sheets, chert on limestone.
- **Refractory bricks without bauxite** (decision 0077,
  crafting rules 1, in worlds where Earth decides where bauxite lies): grog from fired bricks, fire clay from clay with
  grog or crushed quartz, a plain fireclay brick (fire clay, quartz, grog) for tier 1, and crushed kyanite, sillimanite,
  andalusite or corundum in bauxite's place at every tier. Vanilla's recipes stay. **Kyanite, sillimanite and
  andalusite** (ore layers v4): new ores with loose markers in the schist, gneiss, quartzite, slate and phyllite of
  metamorphic belts. **Volcanic-ash mortar:** slaked lime and tephra give 6 mortar in a barrel.
- **Volcanoes inside** (decision 0078, geothermal rules 3): the GVP's
  volcanoes have interiors in real proportions: a cone of the volcano's own layered rock, a lens-shaped magma chamber,
  a conduit with a cupola and a funnel up to the crater, dykes and a sill at 1:50 and finer, and no caves right beside
  them, in basalt, andesite or rhyolitic rock by the volcano's magma.
- Plants and animals where they lived around 1318.
- **Biomes: Earth / Vanilla** on the Earth tab (decision 0075):
  Vanilla turns Earth's biome rules (vegetation zones, wetlands, fire openings, ground cover, ground moisture, winter
  grass, alpine surfaces) back to vanilla's for a new world. Terrain, rivers, coasts, rocks and ores stay Earth's. It
  works with either Nature choice.
- **Climate fix v3** (decision 0018): the land's rain fades into the ocean
  data over a 1° coast band, so soil and plants no longer change in straight lines along the Arctic coasts, Central
  America and SE Asia (227 such stretches, now 67, nearly all real relief).
- **Climate fix v4** (decision 0018, EA-0060): the desert coasts of Peru, Chile
  and Namibia are as dry as CHELSA has them (Lima 434 → 60 mm a year); the coarse ocean data had put the Andes' rain on
  them.

### Weather

- Earth's own rain and thunder; weather rules 6 add cloud decks over cold seas (Peru, Namibia), hail from Earth's
  storms and the weather in the temperature, and give the same weather on every operating system.
- Weather rules 7 for new worlds (decision 0017): high ground rains and snows on as
  many days as its real stations (the rain rate reads the ground's temperature: Denver, the Great Basin, Iran); no rain
  on the desert coasts; the desert Southwest's summer thunderstorms (Phoenix about a fifth of July's days); fog and mist
  from Earth's weather instead of the patterns' (sea fog on the cold coasts, valley fog on clear calm nights after rain);
  and the clouds drawn as thick as Earth's cloud cover, so their edges follow its rain areas.
- Weather rules 8 for new worlds (decision 0017, EA-0020, EA-0073): rain comes in
  showers of a few hours as at the airports (a cool month's rain had lasted 5-12 hours at a time), through the whole day
  rather than mostly in the afternoon, and in warm months as a few downpours and much light rain (fewer rainy days reach
  1 mm: the Great Plains, Florida, Tokyo); Perth's, Adelaide's and Cape Town's winters rain on more days. The month's
  rain hours and millimetres are as before. The weather's warmth and chill is worked out once per 32 blocks and ten game
  minutes, a twenty-fifth of its cost. `/earthweather hail` says when hail next falls here. Hail hurts as vanilla's
  large hail does (it almost never did).
- Weather rules 9 for new worlds (EA-0074): West and Central Africa get the thunder their airports report (Douala about
  210 thunder days a year, Abuja 145, Bamako 115; a third more than before), without more rain.
- A client whose `weatherground.bin` or climate fixes differ from the server's keeps vanilla weather instead of making
  other weather than the server (EA-0118). `/earthweather hail` searches the year off the main thread and answers when
  done. The drawn clouds, wind, hail, fog and thunder use the rain's own hour; the clouds' drift cancels vanilla's own push.
- Earth's hail is drawn and heard in the game (EA-0101): it hurt but showed as rain, because vanilla's weather tick
  overwrote it with its own event.
- The weather costs less (the code review of 14 November): the client works out the fog, cloud tiles, region winds and
  hail once instead of every frame or per asker, vanilla's wind lookup is no longer run and thrown away, and storms out of
  reach cost nothing; older worlds' weather is unchanged bit for bit.
- Earth's weather role in the open sea contracts (`seacontracts:weather`) lets Rough Seas or any other mod read Earth's
  wind, storms and rain without Earth's DLL; it claims itself again if it goes missing. It also gives the sea-level
  air pressure (`pressure`), the barometer World Map reads.

### Earth tab and commands

- The Earth tab has choices for surface ponds, mountain springs and biomes. Start and Start coordinates are on a tab
  of their own (**Earth start**), since the game's text field turns clipping off for everything drawn after it in a
  scrolling list.
- `/earth relight` (above) and `/earth cost`, which measures what Earth's climate hook costs in the running game.
- `/earth site` shows the site drivers where you stand (decision 0080, step 1):
  heat, light on the slope, water supply, soil richness, wetness from the water table, disturbance, and the site type
  they make (dry heath to alder carr), and what plants read from it.
- `/earth woods` counts the trees around you by wood, or with `trace` the tree and shrub picks of new chunks;
  `/earth siterules 0|1` switches the site rules for this session only, to compare with `/wgen regenk`.
- `/earth` subcommands that don't need a position run from the server console. The download status shows the data
  source, its errors and the disk space to admins only.
- `/earth tp` into a square whose GLO-90 heights aren't on this computer yet waits for them at most 2 minutes
  (EA-0121). If they can't be had, it says why (the release unreachable, say) and doesn't teleport you over land that
  can't be made yet; a square no source has still takes the built-in heights, as before.

### Faster start

- The slowest steps of building a world's map model and the story locations' site search run on several cores (half
  the logical processors, at most 8), with the same result as one core
  (decision 0067). A new 1:10 world on the test bench joins in about 55 s.
- **Model cache:** the straits' courses and the sea channels' ways (about 600 KB a world) are kept in
  `VintagestoryData/ModData/earth/cache` and read back at the world's later starts (the same world joins in about 29 s).
  They are used only for exactly the same Earth build, data, runtime and world settings; `ModelCache: false` in
  `earth.json` turns the cache off. The world is the same either way.
- A 1:10 server peaks at about 5.5 GB while it starts, then holds 4.5 to 4.8 GB; 1:5 builds its model in about 29 s and
  peaks at about 7.2 GB.
- **Less memory** (EA-0087): the climate is kept as the data files store it and only the climate fix a world uses, on
  servers and clients (a new world's climate 104 → 44 MB), and terrain tiles keep their heights and ice as 16-bit codes
  (114 → 73 MB at the 320 tiles a server keeps). A new world's server holds about 100 MB less after spawn (1:10 and
  1:5), clients about 60 MB less. Every value is the same. At a server's start (EA-0108) `rivers.bin` is read only by
  worlds on the old river courses (135 MB less until the river network is built, every new world), and once the sea
  referee's islands and coasts are built the ones as read are let go (56 MB less for the session). The surveyed peaks
  (`peaks.json`) take 18.5 MB instead of 50.7 MB (EA-0116 D-R4), with the same summits.
- **Faster around the sea of 1318** (EA-0095): columns where works rules 3 undo the Dutch delta's land (Rotterdam's port,
  the Rhine-Maas mouths, Flevoland, the Wadden Sea) search the coast of 1318 with far fewer lookups: Rotterdam about
  270 → 50 µs a column at 1:100 and 390 → 145 at 1:10, the delta about 5× faster. The terrain is the same block for block.
- **Faster on large islands and wide rivers** (EA-0113): a column inside a large island searches the coast near it
  instead of every edge within half the island's width, and asks for its island once: at 1:10 Åland about 49 → 2 µs a
  column, the islands off Marajó 16 → 6, Maine's 8 → 2. The mask's river water no longer allocates a closure per column
  and skips pieces out of reach before measuring them; the rock strata below every column's top are written a layer at a
  time (the pass 3.1 -> 2.0 ms a chunk at 1:10, 1024 high). The terrain is the same block for block.

### Fixes

- **No straight seams along whole degrees in new worlds** (GenFixRules 5, island rules 4; Fable pass): wide rivers
  read their flow across the 1° tiles' edges (the Amazon on 3° S had a bed step of up to 4 blocks along it); lake shore
  strips follow the whole lake, not its piece in one tile; islands crossing 180° (Taveuni, Rabi) have no notch down to
  the sea along the meridian. Worlds made before keep their terrain (pinned by `SavedWorldDigestTests`).
- **The prospecting pick finds child ores again** (EA-0075): on Earth's own rock it read silver, gold, sylvite and
  peridot as nothing, because Earth's rock replaced the parent ores (quartz, halite, olivine) in the pick's simulated
  column. Those ores now stay, within the layers the deposit may use; `/earth propick [radius]` shows the question
  per column for admins.
- **An Earth world never generates without Earth:** a start whose `earth.json` can't be written back, whose Earth or
  world-generation system failed to start, or whose terrain model failed to build stops the server (one error line). A
  chunk whose terrain failed, or that vanilla's terrain made, is noted in the save and generated again at the next
  start. An Earth save started without Cylinder World is refused. A new world whose first start stopped (no internet
  for Earth's data) is created on the next start.
- **Downloads:** a brief network failure no longer turns a world's GLO-90 squares, outlines or ground data into a
  permanent fallback; one lock for every download into `ModData/earth`; a GLO-90 square that takes too long no longer
  holds chunk loading; a failed prefetch waits before it is asked again; an offline 1.0.x world needs only the files its
  rules read. The GLO-90 download leaves 1 GB free on its disk (EA-0100): "download all" doesn't start without room for
  what is missing and stops at the first square that can't be written, a square fetched as needed is not fetched without
  room, and a square the store can't take is no longer fetched again from Copernicus (on a full disk the download used
  to read four times its size and start again at every opening). A square for chunk generation leaves only 100 MB free,
  and a write refused for a moment (a virus scanner) is tried again before the store counts as failed. Every GLO-90 tile
  has egl-v1's heights (EA-0106), judged by a table of the release's heights checksums in the mod (212 kB), not by file
  bytes, which differ between runtimes: a square converted from Copernicus is kept only with the release's heights, else
  the release's tile is fetched; a tile already on a computer is checked at its first read in a session, and one with
  other heights stays in use while the release's is fetched beside it to take its place at the next start (the old kept
  as `.differs`), so two computers make a world on the same heights. No download or GeoTIFF is taken larger than it can be (a mirror's
  manifest 16 MB, a tile 8 MB, a GeoTIFF 64 MB), and a GeoTIFF of other dimensions than GLO-90's is not kept. Earth's data
  store (289 MB) is checked against its SHA-256 in the read that loads each file instead of a pass of its own at every
  start (EA-0092 A6); a damaged file is still set aside and fetched again before it is used. A local source folder that
  isn't there (a drive not mounted, a typo in the address) is an error at once, naming the setting and the folder, never
  a source that lacks the files (which kept a new world on the 2′ ground sets for good). A square from Copernicus no
  longer waits for the release's manifest first. The Earth tab's "download all", when an opening can't start it (no
  room, no source set), is told to players who control the server, in chat and in the elevation dialog, not only in the
  log.
- **No built-in heights in a GLO-90 world while it runs** (EA-0099): a chunk whose GLO-90 square can't be downloaded
  while the game runs (the network, the release down, a full disk) is no longer made on the built-in heights, which met
  the chunks made later from GLO-90 with a step for good. It is left empty, noted in the save and made at the next start
  with the square's heights; players get a chat line saying the chunks are holes to keep away from and not to build in,
  since anything built there is deleted when they are made (at most every 10 minutes a square), and the square is tried
  again 5 minutes after a fetch failed. A volcano's planning that reaches the
  square leaves the chunk for the next start too. Map regions read there still take the built-in heights for that read.
- **Terrain** (`GenFixRules` 1 to 3, new worlds): dry land below 0 m (the Caspian lowland, the Jordan valley, Death
  Valley, polders) continues from the land at 0 m without a ledge; springs and seeps sit on whole blocks; crops and
  fruit trees in a river's green belt are judged by its rain (the Nile's onions and peaches); dry river beds' gravel is
  scattered, not striped; no crease where the noise's dips switch near a water level (Lake Geneva); a grid lake on flat
  low ground ends along an irregular shore, not a straight one between the 2′ cells (Lake Geneva at the Rhône's mouth
  on the built-in heights).
- **No black rock where snow melts:** vanilla melts snow blocks without relighting, so rock along the snow line lay
  pitch-black in daylight; Earth now relights each melted cell (every Earth world). `/earth relight [radius]` lights
  patches dark from before.
- **Hydrology:** its river query says "rapids" exactly where Earth draws white water and gives a river column's bed and
  surface (`RiverSpanAt`); Hydrology is never handed a stand-in rapids answer, and the query settles far fewer chunks.
- `/wgen regen` keeps rules v4's ore catalogue and the companions' terrain plan; a world upgrade requested in
  `earth.json` survives a start that fails; the climate correction no longer adds up in vanilla's catch-up loops;
  runtime and client patches (grass, ground moisture, season tint, thunder, the creative date) go in whole or not at
  all; a closed single-player world no longer stays in memory; a rivers file out of flow order is refused at load.
- The code was restructured into small parts with one job each and reviewed (Codex, an adversarial review, the code
  review of 11 November 2026: section 11); all
  offline test suites pass.

### New data files

- On the GLO-90 release `egl-v1`: `rivers-flow-glo90-1.bin`, `rivers-outline-glo90-4.bin`, `lakes-glo90-2.bin`,
  `dams-glo90-3.bin`. On `ed-v1`: `shores-osm-1.bin` (2.2 MB). In the mod: `rivers-nonperennial-2.bin` (20 kB),
  `climatefix4.bin` (13 kB) and `weatherground.bin` (40 kB). The
  server fetches them with the rest of Earth's data.

## 1.0.2 back to the 0.16 play-test builds

The notes as they were written for each version.

**1.0.2 (published on Mod DB 2 November 2026):** vanilla's sea-level deposits (saltpeter, most iron and coal, sulfur, borax, gems…) follow
Earth's sea level. They were scaled for vanilla's level (220 at world height 512, 165 at 384) before Earth lowered it to
110/128, so tall worlds had saltpeter coating the ground and those ores sat in hills instead of below sea level. New
chunks only; worlds at height 256 are unchanged. Decision 0045.

**1.0.1 (1 November 2026):** manifest-only release of all three parts. The author field reads "Andris" (it read
"Your Name" in the mod manager), and Earth requires Hydrology **0.6.1**, which is marked required on clients: with 0.6.0
a client without Hydrology was refused on an Earth server and the game's automatic download skipped it. It also
requires Cylinder World **1.0.3**, which keeps Earth's land in its seam band (CW-D31): with 1.0.0-1.0.2 and `PolarIceMode`
"earth", islands on the jump line (St. Lawrence Island, the Diomedes) were cut by a sea channel. Code, data and terrain are
identical to 1.0.0 (only the version stamp differs).

**Shared publication version: 1.0.0.** Earth, Earth Terrain Data and Earth Water Data are three required parts of one mod and use the same release version. This labels the author-tested pre.16 implementation as 1.0.0; terrain, climate and gameplay rules are unchanged. The packager rejects mismatched versions on future builds. Decision 0042.

**Pre.16:** Sea is strongly recommended and optional. Earth generates terrain and supplies its own wind/weather
without Sea. Cylinder World, Hydrology and both Earth data packs remain required. This supersedes the Sea requirement
introduced in pre.13. Decision and verification.

Pre.15 prepares three required downloads below the Mod DB's 40 MB limit: **Earth** (28.5 MB: code, ecology/resource rules, climate/weather), **Earth Terrain Data** (36.4 MB: elevation, summits, glaciers) and **Earth Water Data** (31.6 MB: rivers, coasts, islands, lake overlays). Install all three on client and server, alongside Cylinder World and Hydrology. Sea is strongly recommended. The data packs contain no executable code; Earth verifies their file hashes and routes deferred reads to their owning archive.

Additional fine mountain relief is retained above **3,000 m**, with a 250 m transition; lower terrain remains in the base map. Temperature data keeps the same 2' geographic resolution with **0.5°C storage steps**, changing stored values by at most 0.2°C. Other geographic data and the named-peak catalogue are unchanged. This is an intentional pre-release dataset change; older worlds are outside its compatibility scope. Previous archives remain preserved. Build/offline checks pass; client inspection is pending. Decision 0040.

Pre.14 adds **Summit height correction** to the Earth customization tab: Off or minimum surveyed elevations from 1,000 to 8,000 m, in 1,000 m steps; **3,000 m is the default**. Ordinary named hills receive no extra listed-peak correction at the default. Fuji remains included. The finer ETOPO terrain-detail layer remains active even with this correction off. The choice is saved per new world; older worlds retain their existing corrections. See decision 0039.

**Later author direction, 31 October:** Sea becomes a strongly recommended optional integration. Earth retains its own wind and weather without Sea; a compatible Sea consumes that wind and adds waves, reflections and vanilla-boat sailing. The earlier pre.13 requirement below is superseded for Sea.

Pre.13 made **Hydrology 0.1.10+ and Sea 0.4.0+ mandatory**, alongside Cylinder World 0.11.11+. The manifest declares them and active Earth worlds validate the river-query and wind-provider APIs before adopting world size, sea level or saved terrain settings. Incompatible runtime providers stop Earth startup with a clear error instead of choosing a fallback river layout. Client Sea validation happens before accepting enabled Earth parameters; Hydrology's API remains server-side. Existing terrain settings and the pre.12 package are preserved. See decision 0038 for the engine's excluded-mod boundary and verification.

Pre.12 adds the Earth play style, creation-only ecology/weather choices and varied regional random starts (decisions 0036 and 0037). Other new play styles keep vanilla generation with Earth installed. Offline checks pass; menu and server acceptance are pending.

**Coordinator candidate: not yet accepted in game.** This uncommitted pre.9 revision addresses #16-#18, #21 and
#24-#26 with global climate/native-range rules, a 712-entry Holocene stratovolcano catalogue, marine-only coral
generation, dry desert drainage with imported-flow protection, reservoir classification and shipping straits.
Decisions: 0032 ecology and summits,
0033 coral,
0034 wadis/reservoirs,
0035 straits.

#23's global surveyed catalogue is prepared but awaits the separate download. Run
`tools/bake_peaks.ps1 -InputFile PATH/allCountries.zip` after it arrives; the baker uses GeoNames' explicit elevation,
never its DEM field. The loader uses the baked file, or the nine fallback peaks when absent. A world freezes its
catalogue SHA256. The 15-site fixture tests validate shaping; they are not production catalogue acceptance.

Existing worlds keep their saved terrain. For **future chunks only**, opt in once with
`UpgradeExistingWorldMountainTerrain: true` (mountain surfaces/summits/catalogue) and/or
`UpgradeExistingWorldWaterTerrain: true` (dry wadis, reservoir overlay, straits) in `earth.json`.
Flags reset after adoption. Already generated chunks stay unchanged; seams can occur at an opt-in boundary.
Non-terrain species fixes follow decision 0002 and affect new generation only.

Offline evidence: `tools/run-playtest-issues.ps1` (alpine maps and real pre.8 species baseline), then
`tools/run-playtest-review.ps1` (global ecology, peak baker/loader, corals, rivers/lakes and straits).
Outputs are under `tests/out/playtest-issues/`, including `report.html`, `review-report.html`, CSVs and before/after
terrain renders. The review runner reads existing raw lake metadata in the main checkout; it downloads nothing.
The coordinator will build/test with game assemblies and commit; no game client, install or push is part of this task.

The original mountain-height experiment is documented in the test plan and
decision 0031, including the pre.4–pre.8 default changes. Existing
worlds retain their saved vertical layout and climate rules. Visual acceptance of the new play-test fixes is pending.


**Play-test build 0.16.14-playtest.1** (25 October 2026, same branch): adds Earth 0.16.13 (pool layout 8 and the river
flow query for Hydrology, decision 0027); pair it with Hydrology 0.1.9.

**Play-test build 0.16.14-playtest.2** (26 October 2026, branch `playtest/2026-10-26`): 0.16.14-realseam.1 and
0.16.14-rivers.1 below merged into one build, installed with Hydrology 0.1.10. New worlds get both the real seam
(GutterSeabed 3, with Cylinder World in Earth polar mode) and pool layout 9 (with Hydrology 0.1.10); they are separate
saved values, so existing worlds keep their seam and pool layout. Offline suite: as both branches, only the known Lake
Geneva check fails. Not seen in game.

**Test build 0.16.14-rivers.2** (26 October 2026, branch `claude/congo-gap-pulse` from `playtest/2026-10-26`, not
installed): pool layout 10 for the play-test of layout 9 at the Congo (decision 0027, "Pool layout 10"). Steps follow the
valley ahead, so steep stretches no longer bunch steps 3-5 apart. Where two steps meet on the inside of a bend the ramp
falls evenly, with no wall of falling water (spill) above it. Pair it with Hydrology 0.1.11, whose rapid water throws less
foam so the client's particles no longer pulse. Layouts 0-9 are unchanged.

**Test build 0.16.14-rivers.1** (25 October 2026, branch `claude/river-rapids-issues-3-4` from the play-test branch, not
installed): pool layout 9 for the play-test's river issues #3 and #4 (decision 0027, "Pool layout 9"): the river steps
down one block at a time, at least 7 blocks apart where the valley allows, so each ramp reaches the next step and the
surface has no vertical water faces; a rapids reach's sources carry the river's flow; beside a lake the river changes
level across its whole width. Needs Hydrology 0.1.10 (query version 2) for new worlds to get it; existing worlds keep
their layout.

**Play-test build 0.16.12-playtest.1** (24 October 2026, branch `playtest/2026-10-24`, not merged): 0.16.11 with the
review fixes of `claude/review-fixes-earth` (rounds 1 to 4 and the CHELSA temperature work: `earthdata/temperature.bin`).

**Play-test build 0.16.12-playtest.2** (25 October 2026, same branch): St. Lawrence Island continues across the seam
instead of being split by the gutter's sea channel, in new worlds (decision 0029);
needs Cylinder World 0.11.15-playtest.2 to keep that land in its seam band.

**Real seam build 0.16.14-realseam.1** (25 October 2026, branch `playtest/seam-island-2026-10-25`, from 0.16.14-playtest.1):
new worlds have no seam gutter. The real Earth runs across the jump line, so St. Lawrence Island keeps its real shape
instead of a straight bar across the gutter (decision 0030). `SeamGutter: true` in
`earth.json` gives new worlds the old gutter of open sea.

## 0.1.0 to 0.16.1

- 0.16.1 (not released yet): the game's Singleplayer world list crashed with 0.16.0 installed (`getHoverText` reads
  every mod's `playStyles` without a null check); `worldconfig.json` now has an empty `playStyles` list.

- 0.16.0 (not released yet): an **Earth tab** on the world creation screen and **Cylinder World required**
  (decision 0023). The tab sets the Earth size (the
  width; the length follows at 0.4 × the width), the start (a random place at the starting climate, a capital or
  coordinates) and the Suez and Panama canals; `SpawnPlace`, `SuezCanal` and `PanamaCanal` left `earth.json`.
  Cylinder World 0.11.11 is a dependency, the flat-world layout (`EdgeSea`, `MaxStretch`) is gone, and a world without
  Cylinder World's planet layout keeps vanilla terrain with an error in the log. Offline tests and server self-tests
  pass; the tab not yet seen in the game's screen.

- 0.15.6 (not released yet): no springs or rapids out of frozen rock, no vanilla land animals in Antarctica
  (decision 0021). Vanilla's rivulets (springs in cliffs,
  streams and rapids breaking out of mountain sides) are skipped on ice sheets and where the warmest month is below
  0 °C at their height; vanilla only asked for -15 °C at sea level. Vanilla's goats, bears, foxes, hares, wolves and
  other land animals no longer spawn south of 60°S. New chunks of Earth worlds; offline checks only, not checked in game.

- 0.15.5 (not released yet): story locations near Earth's own spawn (decision
  0016 History). With a Lisbon spawn the village had folded
  back to 615 blocks from spawn and the devastation area was in southern England. Every story location now keeps at
  least 75 % of vanilla's distance from spawn and from its parent. With Cylinder World 0.11.11, Earth hands it its
  spawn, so vanilla's story chain (and the devastation area's vanilla spot) starts there instead of at Cylinder World's
  own spawn (10.75°E, 44°N). A devastation spot with no dry land near it searches around the mirrored offsets like the
  other sites. New worlds only. Server tests (Cylinder World 0.11.11): Lisbon spawn, 1024000², seeds 12345 / 777 /
  424242: village about 13 500 blocks from spawn near Córdoba, devastation area in La Mancha (40.2°N 3.8°W, 39.3°N
  3.2°W, 39.2°N 4.0°W; the third had open sea at vanilla's spot); default spawn at 256000 × 102400: unchanged chain
  distances, devastation area in Karelia. Every site at or above its floor; not played.

- 0.15.4 (not released yet): the land as before the Suez and Panama canals (decision 0020).
  GSHHG splits the continents along the canals, so in big worlds with outline coasts (0.14.5) the Suez Canal was a sea
  channel a few blocks wide and Gatun Lake stood at sea level with rivers stepping into it, whether or not the canal
  option was on. `coasts.bin` now closes those gaps; with `SuezCanal` / `PanamaCanal` the mod cuts its own wide canal,
  and the Great Bitter Lake becomes part of the canal's sea. Offline checks at 512k only; not checked in game.

- 0.15.3 (not released yet): the seam is a straight meridian, 169.25°W (decision 0019):
  meridians are straight near the Bering Strait and the poles too (Wmap's grid showed them bent), the sky's longitude
  equals the map's everywhere, the world's centre meridian is 10.75°E. Not compatible with existing worlds. Offline
  tests pass except one noise-sensitive Lake Geneva shore check (see the decision); not checked in game.

- 0.15.2 (not released yet): review fixes for the weather (decision 0017 History):
  storm caches that survive the server catching up on missed hours, weather rules v2 with the data fingerprint sent to
  clients, one canonical time for rain, `RainFrequency: 0` without storm rain, local-sun showers only when AstraTerra's
  sun follows longitude (decided by the server), 15 MB instead of 60 MB of weather data per side.

- 0.15.1 (not released yet): the weather's prevailing winds and cloud cover from the NCEP/NCAR reanalysis' monthly
  means (`weather.bin` v2; `tools/download_data.sh` fetches the three files); UDel's missing precipitation months are
  filled in the weather's data, which removes one-row rain stripes across Siberia and Kazakhstan. New worlds also get
  the climate without those stripes (`earthdata/climatefix.bin`, decision 0018:
  straight lines in forests and grass across Africa, Siberia and Kazakhstan); older worlds keep theirs unless
  `UpgradeExistingWorldClimateData` is set once.

- 0.15.0 (not released yet): Earth's weather (decision 0017, [README](README.md#weather)):
  rain, clouds, prevailing winds and storms from each place's real monthly climate, multiplayer-safe and unsaved;
  `earthdata/weather.bin`; config `Weather`, `WeatherPace`, `RainFrequency`, `StormFrequency`; `/earthweather`. Offline
  weather tests and the server self-test pass; not played.

- 0.14.8 (not released yet): story locations (decision 0016).
  Surface buildings get a levelled pad that follows their own footprint, at the ground's own height there, instead of a
  ~670-block disc (flattened down to sea level for the village and Tobias' cave). Tobias' cave, whose schematic is a
  hill, looks for hilly surroundings. The devastation area stays on vanilla's own spot when it is dry land (else the
  nearest dry land), with a pad under its tower only. Story heights are set from the site at every start; older worlds
  keep their sites and heights. Vanilla ruins, other worldgen structures and villages only generate between
  `RuinsNorthLimit` (70°N) and `RuinsSouthLimit` (60°S), in new chunks of every world.
- 0.14.7 (not released yet): the seam gutter's floor is the real seabed in new wrapping worlds
  (decision 0015; Cylinder World 0.11.6 keeps it in its seam band).
  Decision 0013: island rules
  v3: small islands in an estuary stay whole where a river's centre line or exit channel crosses them (the Tagus cut
  straight strips through its islands near Vila Franca de Xira). Delta branches share their river's water: the
  Mekong splits at Vàm Nao into the Tiền and the Bassac, half each, instead of all of it going down the Bassac as one
  54-block canal. River widths (decision 0014): the standard world's widths
  are a floor in blocks on bigger maps and rivers are as wide as they really are where that is wider, so on very big
  maps the largest rivers reach their true size (the Amazon ~357 blocks at a 4 million ring, was 1406) while small ones
  stay playable (a 100 m³/s river 12 blocks, was 233); worlds up to the standard 204 800 ring are unchanged. New
  worlds only; existing worlds opt in with `UpgradeExistingWorldIslands`, `UpgradeExistingWorldRiverDeltas` and
  `UpgradeExistingWorldRiverWidths`. (Test builds called 0.14.6 had the river changes without the gutter seabed.)
- 0.14.5 (not released yet): the big land's coasts from GSHHG outlines in new worlds whose 2' grid cells are at least
  32 blocks wide (rings from about 350 000 blocks; decision 0012): headlands,
  coves, fjords and spits at their true size instead of the grid's 3.7 km cells; the Sognefjord open to Flåm, polders
  as land. New file `earthdata/coasts.bin` (9.5 MB). Standard 204 800 worlds are unchanged; existing large worlds opt
  in with `UpgradeExistingWorldCoasts`.
- 0.14.4 (not released yet): island rules v2 for new worlds: where GSHHG traced a small island's outline from a
  raster (straight runs of ~550 m with 45° cuts) the corners are rounded off (Čiovo off Trogir had 50-block staircases
  with a 4 million block ring; at 204 800 the steps are about 3 blocks and the rounding moves the shore by under one).
  Existing island worlds keep v1 until `UpgradeExistingWorldIslands`.
- 0.14.3 (not released yet): eased lake shores for new worlds (decision 0011).
  The grid raised all dry land within 3 cells (about 11 km) of a lake to the lake's level, so where the ground falls
  away from a lake (its outlet valley) it stood as a flat plateau at the water's level ending in a cliff up to 12
  blocks high along the cell edges (south of Lake Bolsena and Lake Bracciano near Rome). Now only the land touching a
  lake keeps the raise; further out it slopes down to the real ground (`earthdata/shores.bin`). Existing worlds keep
  their terrain unless they opt in with `UpgradeExistingWorldLakeShores`.
- 0.14.2 (not released yet): the sky longitude service, `EarthMapSystem.LongitudeAt(x)`, handed to AstraTerra by
  reflection when it has `SetLongitudeProvider` (not in AstraTerra 0.15.0), so its sun, moon, stars and clock follow
  the real meridians (decision 0010, phases 1–2; see "Day and night by
  longitude"). No change to terrain or saves. Offline tests pass; not yet checked in game.
- 0.14.1 (not released yet): river ends and the Lisbon bar, for new worlds (existing ones opt in with
  `UpgradeExistingWorldRiverEnds` and `UpgradeExistingWorldRiverChannels`): rivers continue downstream to their end
  (18 rivers had gaps or stopped where their discharge dipped), 18 terminal lakes in `lakes.bin` (the revived Aral
  Sea, Lop Nur, Lake Chad, ... with green shores, and the natural salt lakes), rivers led on to a fjord, estuary or lake they stopped short
  of (100 in the test world), wadis fading out (218); river exit channels as deep as the river (the Tagus 7) and out
  past the bars. Worlds with river ends find the rivers' seam crossings by the ring's geometry: with rings from about
  1 million blocks the old 4000-block test also dropped real pieces of rivers (111 at 4 million blocks), leaving gaps.
  Also: a failed ore activation now really leaves vanilla deposits (the native generators are restored); `/earth map`
  needs about 3 bytes per pixel instead of ~100, runs one at a time and writes the PNG as it goes;
  `StorySearchRadius` is limited to 64–50 000 blocks (0 searched forever). New worlds have at least 6 blocks of sea
  away from the shore (was 5; existing worlds opt in with `UpgradeExistingWorldSeaDepth`), so a carrack (draws about
  4.4) has room over the Bahama banks, Florida Bay and Torres Strait; reefs still rise above that and stop her. Design decisions are recorded in
  docs/decisions.
  Ore rules v3, Earth-like ores (decision 0006), reach regional-ore worlds in new
  chunks: the coal basins (the UK, the Ruhr, Silesia, the Appalachians, ...) have up to three continuous seams of
  bituminous coal and anthracite, the first a few blocks down, about 7,400 coal blocks per chunk in a full basin
  (`Ores.CoalBasins`); deposits no longer jump to any host rock in the column (lapis, phosphorite, limonite, coal and
  galena had been 8–150× too common); known districts fill any rock (Kimberley, Broken Hill, the salt domes at full
  height); surface copper and tin at vanilla's rate everywhere, also in limestone; deep copper's floor doubled; the
  prospecting pick reads what is placed. The great iron districts (Kiruna, Krivoy Rog, Lorraine, Carajás) get iron
  formations, ore bodies a few hundred blocks across and up to 8 thick (`Ores.IronFormations`), and every other
  resource's great districts rich ore bodies (`Ores.RichDistricts`); the game's ore frequency setting scales them all.
  Balance is config, not code: each resource blends a background map and the real-data map with `BackgroundWeight`
  and `EvidenceWeight`, and its ore bodies take a district ramp (`DistrictFrom`, `DistrictTo`) and a `Richness`. The
  coal ramp moved to evidence 0.45–0.75, halving the Ruhr's coal measures to 35,000 km² of world.
  Robustness: a failed story placement keeps vanilla's positions, a newer
  geology version uses the current rules instead of vanilla strata, spawn stays on the map when it is shorter than the
  Earth, `/earth tp ... water` searches in the background.
- 0.14.0: small islands (under 1000 km²) come from their real outlines (GSHHG full resolution), at their true size,
  only where they are at least `MinIslandBlocks` (4) blocks wide in the world: about 40 m wide with a 4 million block
  ring, 300 m with 512 000, 800 m with 204 800. ETOPO's false islands on reef rims are gone: the chains along the Great
  Bahama Bank's southern rim and around the Tongue of the Ocean were 10–95 m hills where there is only reef, and the
  bicubic sample added ridges of up to +35 m at the drop-offs. New worlds get the islands; existing worlds opt in once
  with `UpgradeExistingWorldIslands`, and until then see the terrain unchanged. Also in 0.14.0: the waterfalls, river
  exits, canals (0.13.3) and the Antarctic gutter bridge (0.13.2). Checked on a fresh 512 000 × 204 800 world: terrain
  = model in 99–100 % of columns at the Bahama rims, the Exumas, Victoria Falls, Niagara, Lisbon and the Antarctic seam.
  Known issue: ore balance, see [Known gaps](README.md#known-gaps--next-steps).
- 0.14 pre-releases: the underground shelter cities, their room generators, the Room Lab helper and their design
  document (`docs/lore-translocator-network.md`) moved to the Earth Ruins mod (`../Earth ruins`, 2026-10-14), which
  places the cities through the companion terrain API. Earth Map has no city code or `UndergroundCities` setting any
  more; worlds made with an earlier 0.14 pre-release keep their cities when Earth Ruins is installed.
- 0.13.3: waterfalls on the large rivers in new worlds. Victoria Falls was four one-block steps spread over 400
  blocks, flatter than Niagara's cascade; now 14 listed falls drop their river at once (Victoria 22 blocks, Niagara 11
  in a 384-high world). Existing worlds opt in once with `UpgradeExistingWorldRiverFalls`. `/earth checkrivers` lists
  them as waterfalls, apart from unexpected falls. River exits to the sea are dredged for ships: before, a carrack
  (4.5 deep) got stuck at the Tagus narrows 108 blocks short of Lisbon's waterfront, now it reaches it; 572 of 573
  ship channels (512k world) have at least 11 blocks of 6-deep water all the way out (the Klamath's river ends above
  sea level behind the coast in the data). Optional sea-level Suez and Panama canals with their lakes (`SuezCanal`,
  `PanamaCanal`, off by default). Existing worlds opt in with `UpgradeExistingWorldRiverChannels` /
  `UpgradeExistingWorldCanals`.
- 0.13.2: Antarctica continues across the seam gutter in new Cylinder World worlds (before, the gutter cut a strait
  about two kilometres wide through the Ross Ice Shelf and the polar plateau). Existing worlds opt in once with
  `UpgradeExistingWorldGutterBridges`. Needs Cylinder World 0.11.3 or newer, which stops flattening its seam band there.
- 0.13.1: ore evidence v3 adds an authored best-guess layer (480 mines, districts and basins from general knowledge,
  weighted below survey data) for regions the public data misses: Tavan Tolgoi, Moatize and Nord-Pas-de-Calais coal,
  Inkai uranium, Sicilian sulfur, Kibali gold, gemstone districts (Mogok, Ratnapura, Minas Gerais, …). Existing
  worlds pick it up in regions not yet generated.
- 0.13.0 (world layout remains v11; tree/fauna/ore rules v2, geology rules v2 for new worlds): a review of the
  0.9–0.12 regional features fixed:
  - **Saves never fail to load** because of a game or mod update, a data change or a missing hook: the system
    concerned logs and falls back. `UpgradeExistingWorld*` flags are one-shot and can also switch a feature off.
  - **Ores**: clay, peat, quartz and starter copper/tin had collapsed to ~1–7% of vanilla (a vanilla ore map was
    being applied on top of Earth's chance); they are back to vanilla rates, with rate classes for progression ores
    (copper, tin, iron, coal) and the 0.12 effective rate for the rest. Tin searches the column for a host rock, the
    prospecting pick reads Earth's rocks, deposits above ground are skipped, gold/silver follow their own evidence.
    The evidence maps were rebuilt with tiered record weights, repaired polygons, more global sources and geological
    priors.
  - **Geology**: clay and peat are weighted instead of vetoed (relief in metres, river beds no longer count as cliffs);
    new worlds get rock layers at absolute depths (valleys expose lower beds), chalk with flint, kept kimberlite and
    suevite, patchy gravel, filled coasts and volcanic sequences, and contacts without the 0.5° grid. Existing
    regional worlds keep their v1 rock layers bit for bit.
  - **Trees**: native → regional stand-in → climate tiers (no bare forests), Earth climate envelopes for provider
    trees, spruce in the hemiboreal/boreal mix, corrected taxa, blended botanical borders, shared alias weights, a
    ~70× faster pick. **Ground plants** from Floral Zones follow native ranges (`/earth plants`).
  - **Fauna**: no startup failures without providers, corrected ranges (golden wolf, Snares penguin, Lord Howe
    swamphen, aurochs, Antarctic coast), 33 → 11 held taxa, generic carcasses, `FaunaRangeProfile` natural/current.
  - River lookup per terrain column ~12× faster (identical results); companion terrain sites are recorded in the save.
- 0.12.0–0.12.2: regional ore deposits from evidence heat maps, peat-based bog iron, coherent rock contacts; river
  grid index for very large worlds; local terrain expansion for companion mods.
- 0.11.0: salt-evidence and deposit-gate corrections.
- 0.10.0 (world layout remains v11): independently versioned regional geology and optional fauna, with saved
  material mappings, native-range evidence, coverage diagnostics and configurable extinct animals. Metal ore
  evidence maps are research inputs; geographic metallic ore generation is deferred.
- 0.9.0: native botanical-region trees with optional Floral Zones and Wildcraft/Herbarium mappings.
- 0.8.0 (world layout v11): river widths grow with the world's size (a larger world keeps the same proportions;
  `RiverWidthScale` still multiplies on top); straighter courses for the wide rivers: loops that would touch
  themselves are cut off like meander necks (`RiverStraighten`, 0..1) and bends shorter than a few river widths are
  smoothed with a Gaussian along the river (`RiverSmoothWidths`, default 2), keeping confluences, mouths and lakes in
  place. The river audit follows the courses as laid out.
- 0.7.0 (world layout v10): rivers 1.5 times wider (Daugava ~21 blocks at its mouth, Rhine ~31, Danube ~42, Amazon
  ~72) and a block deeper; navigable from 100 m³/s (was 150: about 25 % more river); each river continues upstream
  along its main branch as a stream narrowing to one block at 20 m³/s instead of starting at full width (`Streams`:
  `ends`, or `all` for every stream down to `StreamMinDischarge`, or `none`). The data now holds rivers down to
  20 m³/s (620 000 reaches) so much larger worlds can use more of them. Existing configs get the new river defaults.
- 0.6.0 (world layout v9): permanent snow above the snow line (where no month is above freezing; bare rock on
  cliffs); seas at least 5 blocks and lakes at least 4 blocks deep away from their shores (Neva Bay, the Gulf of
  Riga, highland lakes such as Lake Victoria were 1-2 blocks); near water the terrain noise no longer dips land
  below the water level (lakes ended along data-cell edges, e.g. south of Kilimanjaro); a lake downstream on a river
  is never higher than the lake upstream (Lake Constance's Untersee was 16 m above the Obersee, so the Rhine ran
  uphill between them); fjords and sounds stay connected water (at 2' they were averaged with their walls and fell
  apart into pools); where water meets water 2+ blocks lower (a lake above a fall, rivers touching at different
  levels) a curtain of falling water joins them instead of a standing wall; no rivers on the ice sheets (HydroRIVERS
  draws flow lines across Greenland's ice); shallow-water structures stay out of rivers; dammed sea arms (the
  IJsselmeer, the Lauwerszee) are sea again, without the land strips their dikes left; a deep-sea smoothing in the
  bake no longer lifts deep fjords (Sognefjord) above sea level; reservoirs whose HydroLAKES name isn't a lake's are
  removed (Nyumba ya Mungu below Kilimanjaro), with a short list of dammed natural lakes kept (Hongze, Skagern).
- 0.5.5: `/earth tp` aboard a boat or ship (or with `water` at the end) lands on the nearest open water instead of an
  island; a client fix for a game race that crashed the client ("Index was outside the bounds of the array" in the
  network thread) when map chunks load and unload at the same moment, as when crossing Cylinder World's seam.
- 0.5.4: water in the blend zone of a flattened story site stays water.
- 0.5.3 (world layout v8): story sites keep their flattened area clear of rivers (the treasure hunter's site had cut
  the Rhine at Düsseldorf) and flattening never removes river water; lakes keep their level when the river leaving
  them falls steeply (Niagara had pulled Lake Erie and Lake St. Clair 5 blocks down); lake and sea points in the
  river data keep their exact level (the Detroit and Niagara rivers had taken the Great Lakes' bottom); beach edges
  follow the ground instead of the data grid (no more rectangles on flat deltas); `/earth checkrivers` checks every
  river of a world.
- 0.5.2 (world layout v7): every river that ends near sea level is continued along the lowest ground to the open
  sea, through estuaries that ETOPO has as flat land (the lower Yenisei, the Gambia, Chesapeake's James River, Suisun
  Bay) and down fjord valleys: 780 of 866 river ends reach the sea, 23 end in lakes, 60 in inland basins, 2 small
  fjord rivers (Namsen, Arnaud) still stop short. Under water the terrain's detail noise no longer rises above the
  surface (no false islands closing bays and fjords).
- 0.5.1 (world layout v6): river mouths open into the sea (HydroRIVERS lines that stop short of the coast are continued
  to it; the Daugava, Seine and Loire ended inland), channels keep their depth through shallow estuaries, the water
  between neighbouring columns is settled like VS's liquid spreading (no step without a ramp, no water standing above
  the bank), no bare-rock blobs at shores, no ruins in rivers (the whole footprint is checked).
- 0.5.0 (world layout v5): navigable rivers — pools with flowing-water ramps at the steps (placed after vanilla's
  block layers, so no more soil at the steps), rapids where the real river is steep, the same channel depth all along,
  no modern dams or reservoirs, rivers meeting lakes, seas and each other at the same level; the Nile belt wider with
  steppe at its edge; a hot-dry forest type (acacia, prickly moses, ebony instead of maples and oaks); shrubs follow
  the rainfall; `/earth boattest` builds test canals for boats.
- 0.4.0 (world layout v4): large rivers (HydroRIVERS) with navigable widths, flowing water at steps, river banks and
  green belts in deserts.
- 0.3.0 (world layout v3): stronger height curves tuned for world height 384, real seasonal temperature swing per
  place, dry-summer (Mediterranean) climates, forest types for the species mix, no ruins on the sea floor and no swamp
  trees in the sea. Algernon's Watersheds is incompatible (both replace the terrain generator; Earth Map logs an error).
- 0.2.0 (world layout v2): beaches flush with the water with sand/gravel, land strips between coastal lakes and the
  sea, coastal lake levels snapped to sea level, rainfall recalibrated (pines in the north, rainforest trees in the
  tropics). Worlds created with 0.1.0 log a warning: new chunks use the new coasts and may not line up with old ones.
- 0.1.0: first proof of concept.
