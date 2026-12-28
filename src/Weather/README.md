# Weather

Earth's weather: rain, cloud, wind, storms, thunder, hail and fog that follow the real climate of each place and month,
in place of vanilla's random weather. The game-free model is in `Core/`; the adapters that put it into vanilla's weather
are beside it. Decision 0017 (`docs/decisions/0017-weather.md`) is the design; the audit of this code is SU-0013's A01
and A02 (the suite's code audit of November 2026).

## What the player sees

- Rain where and when it rains there: wet months and dry seasons, monsoons, desert coasts that hardly ever rain, rain
  events as long as real ones, afternoon showers over land, a few downpours and much drizzle.
- Clouds that follow the rain areas, low cloud decks over cold seas, and cloud patterns picked to fit the cover.
- Winds that blow as the real prevailing winds do (trade winds, westerlies, monsoons), with drift and gusts, carried
  into trees, waves, wind chill, particles and the clouds' drift.
- Windmills that run at full speed on a good real site (an open coast or ridge, about 7 m/s) and turn slowly on a calm
  day: they get their own reading of the wind, as vanilla's windmills are tuned for vanilla's stronger wind. The wind for
  full speed is a world setting on the Earth tab (Windmills: wind for full speed, `earthWindmillWind`: 3, 5,
  7 by default or 10 m/s, or Real wind: full speed only in a gale, about 15 m/s), which a running world may change. Nothing else that reads the wind changes.
- Tropical cyclones and mid-latitude lows that form, travel with the steering winds and pass, with their wind, rain
  and pressure.
- Thunderstorms as often as the lightning climatology says, with strikes near the player and distant thunder; hail in
  the strongest of them; sea fog on cold seas and valley fog on calm, clear, humid nights.
- `/earthweather` (alias `/ew`): here, forecast, storms, thunder, fog, hail and a map, for every player (it needs only
  the chat privilege).

## How, step by step

1. **The month's climate** (`WeatherData.Sample`): weather.bin's normals (rain, temperature, land, the reanalysis'
   winds and cloud), bilinear in space and linear between month middles. At load, the tropical rain band's latitude for
   every month and degree of longitude (`WeatherData.FindItcz`, read by `WeatherData.ItczLat`).
2. **The place** (`WeatherModel.Place`): block position to latitude and longitude, the normals there; on desert coasts
   rain is scaled down by the weather's ground (`WeatherGround.PrecipScale`, weather rules 7).
3. **Rain** (`WeatherModel.RainChanceFor`, `WeatherModel.RainRate`): the month's rain chance and the rate while it rains,
   fitted to airports' reports. Three noise fields carried by the steering wind (`WeatherModel.Advected`): fronts of
   800 km, showers of 600 blocks and wet or dry spells of 2,000 km, each mapped to a normal variable
   (`WeatherNoise.Gaussianizer`). Their mix gives the rain field; `WeatherModel.CloudnessFor` turns it into vanilla's
   "rain cloudness" (rain above 0.5), with the afternoon peak and the skew (`WeatherModel.RainSkew`).
4. **Clouds and pressure** (`WeatherModel.Sample`): cloud cover with the cold seas' low decks
   (`WeatherModel.LowCloudDeck`), pressure and the prevailing wind, in one sample.
5. **Wind** (`WeatherModel.WindAt`): the prevailing wind (from the reanalysis, or laid out around the rain band by
   `WeatherModel.PrevailingAt`), plus drift, the storms' circulation and gusts, capped at 1.5 units
   (`WeatherModel.MaxStrength`). Steering winds aloft: `WeatherModel.SteeringKmh`.
6. **Storms** (`WeatherStorms`): per 5° cell and 12 weather hours, tropical cyclones and lows form by how suitable the
   place and month are (`WeatherStorms.Suitability`), travel with the steering winds and add their wind, rain and
   pressure drop (`WeatherStorms.Influence`).
7. **Thunder and hail** (`WeatherModel.ThunderAt`, `WeatherModel.HailAt`): the top of the shower field, as many thunder
   days a month as the lightning climatology gives (`Thunder.DayShare`), with the afternoon peak; hail in the strongest
   part by the ground's temperature (`WeatherModel.HailShare`).
8. **Fog** (`WeatherModel.FogAt`): cold-sea fog, radiation fog after rain on clear calm nights (`WeatherModel.NightHours`),
   and heavy rain thickening the air. The client draws the fog of the player's own place, not of vanilla's weather regions
   (EA-0476), so the air is thick only where it rains or the fog lies, and lets it follow over a few real seconds
   (`WeatherDrawCache.DrawnFog`).
9. **Temperature spells** (`WeatherModel.TemperatureAnomaly`, `WeatherModel.SeasonWeather`): warm and cold spells and the
   wet day's cooler afternoon, per 32-block cell and 10 game minutes. `EarthClimateHooks` (src/Climate) adds them to the
   live climate. Vanilla's world-wide date-only temperature noise (`ModTemperature`, sd about 1.9 °C, whole game years
   off by about the same) is taken out with vanilla's season and day where the monthly layer runs (seasons rules 1), and
   from weather rules 11 also where it doesn't (`EarthClimateHooks.WeatherTerm`: RealSeasons off, or the layer's tile not
   here yet), so the day-to-day spread is the spells' alone (EA-0337).
10. **Into the game** (adapters): `EarthWeather.Watch` builds the model when the world's params arrive, keyed with the
   game's shared random seed (`api.World.Seed`; decision 0130), and checks the handshake (rules, weather.bin's
   and the ground's signatures, and `EarthWeather.SettingsUsable`: pace, rain and storm frequency within earth.json's
   ranges, EA-0432); otherwise vanilla's weather stays. Its
   patches give vanilla Earth's rain (`EarthWeather.RainCloudnessPostfix`), cloud patterns
   (`EarthWeather.RandomWeatherPatternPrefix`), hail (`EarthWeather.PrecipitationStatePostfix`), fog
   (`EarthWeather.RegionFogPostfix`), cloud thickness (`EarthWeather.CloudThicknessPostfix`) and wind
   (`EarthWeather.OnGetWindSpeed`, `EarthWeather.RegionWindPostfix`, `EarthWeather.CloudTickPrefix`), the vanilla readers
   that take wind X as strength get its length (`VanillaWindVector.Apply`), windmill rotors turn by their own reading
   of it (`EarthWeather.WindmillRotorPostfix` after vanilla's rotor reads its wind, CheckWindSpeed, on both sides;
   the curve is `EarthWeather.WindmillWind`: a straight line from calm, the setting's real wind with vanilla's height
   bonus at the rotor giving vanilla's full speed 0.6, capped at vanilla's strongest wind 1.5; the setting is read from the
   world config on each side by `EarthWeather.WindmillSetting` and `EarthWeather.WindmillFullSpeedMps`, 7 m/s where it is
   missing or not one of the choices, no scaling for Real wind, and is not part of the world's saved parameters; EA-0428),
   rain is drawn along its drops' paths
   (`RainStreaks.LoadShaderProgramPostfix`), and light returns where snow melts (`SnowMeltLight.SnowPostfix`).
   `EarthThunder.StrikeTick` strikes lightning near players where the model has thunder (vanilla's region lightning off,
   `EarthThunder.RegionTickPrefix`); `EarthThunder.ClientTick` plays near and far thunder.
11. **For other mods**: the open sea contracts' weather role, `seacontracts:weather` (`WeatherContract.Build`, claimed by
   `EarthWeather.ClaimRole` when no world owner of priority 100 or more holds it, `WeatherContract.MayReplace`); Sea gets
   Earth's wind as its provider (`EarthWeather.LinkSea`). World Map reads `EarthWeather.Model` for its barometer. Seasons
   reads each place's twelve months of rain and temperature from `earth:seasons` (`SeasonsContract.Build`, put there by
   `EarthWeather.PublishSeasons`), for plants that rest in dry seasons. On a dry land river's flood plain no month is worth less
   than a watered one (flood green rules 2, `WeatherModel.Watered`, the mod's own `flood-reach.bin`, on both sides).

12. **Rough Seas** makes its own weather with no switch: an Earth world with Earth's weather warns the host at its start
   (`EarthWeather.RoughSeasNotice`, D73).

## Why

The weather is a pure function of the world's key, layout, place and time: nothing is saved, every side computes the
same. The key is the game's shared random seed, which the game saves and sends to every client and which vanilla's weather
uses; the generation seed stays on the server (decision 0130). A change of any number in
the model changes the weather of every existing world. So the whole model is one frozen rules
version (weather rules 9, 10 or 11, `WeatherSettings.Rules`), every transcendental goes through `PortableMath` (the same bits on every machine), and the model's own
caches never change a result (each is keyed by the model's `WeatherModel.Id`). The draw cache is the exception, on
purpose: `WeatherDrawCache` hands the game fog and cloud cover up to `WeatherDrawCache.DrawHours` (0.02 game hours) old,
and fog up to 2 blocks or 2 m of ground off, as the game asks for them many times a frame; its region wind and hail are the model's
exact answers.

## Data and sources

| File | What | Made by | Sources |
| --- | --- | --- | --- |
| `earthdata/weather.bin` | monthly normals on a 0.5° grid: rain, temperature, land; v2 adds 10 m winds and cloud | `tools/bake_earth.py --weather-only` | University of Delaware v5.01 (land), GPCP 2.3 and NCEP/NCAR Reanalysis 1 (oceans; winds and cloud) |
| `earthdata/weatherground.bin` | the height each cell's temperatures were reduced from, for the desert coasts' rain | `tools/bake_earth.py --weather-ground-only` | ETOPO 2022; with climatefix4.bin's rain |
| `earthdata/weatherwetdays.bin` | rules 12: how many days a month's rain falls on, a lever per 2° land cell and month (decision 0147) | `tools/bake_wetdays.py`, then `WeatherTests wetbake` | CRU TS 4.08 wet-day frequency |
| lightning, rain events, rates | fitted constants in `Core/Thunder.cs` and `Core/WeatherModel.Rain.cs` | `tools/fit_thunder.py`, `tools/iem_metar_precip.py`, `tools/iem_metar_thunder.py`, `tools/ghcnd_dryspells.py` | WGLC lightning climatology, IEM METAR reports, GHCN-Daily (credits in `earthdata/ATTRIBUTION.txt`) |

## Rules numbers

| Number | Values in worlds | Where |
| --- | --- | --- |
| `EarthParams.WeatherModelRules` (field 201) | 9 in the 2.x worlds made before the fix window (floor 9), 10 in worlds made with F7's build, 11 in worlds made up to 2.3.0-rc.2, 12 in new worlds; run as `EarthParams.WeatherModelRulesRun` | the whole model (`WeatherSettings.Rules`, newest `WeatherSettings.Newest` = 12); rules 10's flags on `WeatherSettings` (`SmoothEquator`, `StormEdgeFade`, `CoastalDecks`, `OneSteeringClamp`) and the live temperature's sun times (`WeatherSettings.SunFromDayStartRules`, read by `EarthClimateHooks`); rules 11's `NoVanillaNoise` (read by `EarthClimateHooks`; the model's answers are rules 10's) |
| `EarthParams.WeatherRules` | the build's handshake, `EarthWeather.RulesVersion` (12) at every start | `EarthWeather.Watch` keeps vanilla's weather on a mismatch |
| options | `EarthParams.WeatherPace`, `EarthParams.RainFrequency`, `EarthParams.StormFrequency`, `EarthParams.WeatherLocalSun`, `EarthParams.Weather` | `WeatherSettings` (pace, frequencies), the local sun (`WeatherModel.LocalHourOffset`) |
| `Thunder.RulesVersion` | 2, a label in the log | nothing branches on it |

The ground (`WeatherModel.Ground`) is set in every world; without it the model reads weather rules 7 as 6 (a branch only
the weather ruler and the tests take).

## Tests and probes

- **The weather ruler** (`tools/Invoke-Ruler.ps1 -Level Weather`, `tests/Ruler/Weather.cs`): the game-free model's
  public queries (the model, the storms, the role's five weather delegates, the data's readers, the thunder climatology,
  the noise), bit for bit, on fixed places and times, built from a ruler commit and fed only the candidate's DLL. It was
  made on the weather pilot's branch. It does not measure the adapters (the climate hooks, the lapse, the patches, the
  lightning, the snow-melt light, the rain shader), the draw cache or the role's `revision` delegate: a move of those
  files is shown by the start order, the patch order and level B, and a change to them needs a ruler that measures them
  first.
- `tests/WeatherTests` (climate fit, events, thunder days, fog, rules 6 and the rest), `tests/WeatherContractTests` (the
  role's rules), `tools/weatherprobe` (a third-party consumer of the role, on a bench). All three are on the ruler's
  protected list.
- Not measured yet: the draw cache (`WeatherDrawCache`) and the patches' formulas are internal, so the ruler would have to
  call them by reflection, which it does only for their constants today. Until a ruler measures them (before B1 changes
  them), a move of their files is shown by `tools/ModSystemOrder`, `tools/Test-PatchOrder.ps1` and level B.

## Limits and what comes next

- The adapters' inputs (SU-0013 step B1): EarthMapSystem's Start hands `EarthWeather`, `EarthThunder` and `SnowMeltLight`
  the side's root (`src/Root/README.md`) and the thunder and snow-light binders (`src/Host/README.md`); the weather reads
  the params, data, config, model and longitude from the root, and writes /earthweather's seasons line through
  EarthMapSystem's report. `ClimateLapse` binds through its binder, and `EarthClimateHooks` (in `src/Climate`) reads the
  root too. No adapter of this folder reads the host any more.
- `WeatherModel` and `WeatherStorms` are one cycle (storms read the model's settings, data and steering), inside this
  folder; audit A01's open question 2.
- The climate adapters of the same audit area (`ClimateLapse`, `EarthClimateHooks`, `ClimateCost`) are in `src/Climate`;
  `CylinderCompat` is in `src/Companions`; `WeatherNoise` is the kernel's (`src/Kernel/Core`).
