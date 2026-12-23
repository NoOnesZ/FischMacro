using System.Collections.Generic;

namespace FischMacro
{
    internal static class RodCatalogData
    {
        private static RodProfile P(string n, string c, double ctrl, bool cu, bool wc, string d, int tr, int tl, int ar, int b1, int b2, int b3, int tt, int at, int bt, bool cf)
        {
            return new RodProfile
            {
                Name = n, Category = c, ControlStat = ctrl, HasCustomUi = cu, HasWikiColors = wc, Description = d,
                TrackColor = tr, TargetLineColor = tl, ArrowColor = ar, BoxColor1 = b1, BoxColor2 = b2, BoxColor3 = b3,
                TargetLineTolerance = tt, ArrowTolerance = at, BoxColorTolerance = bt, UseContrastFallback = cf,
                AdaptiveDimming = true, DetectionFps = 60
            };
        }

        // Standard (non-Custom UI) Fisch rod names used by WinRT OCR to auto-map equipped rods to Default UI.
        private static readonly string[] StandardRodNames =
        {
            "Abaia's Spite", "Abyssal Specter Rod", "Acidgrinder", "Adventurer's Rod", "Anchor n' Chain", "Ancient Idol Rod",
            "Antler Rod", "Arctic Rod", "Artisan Rod", "Astral Rod", "Astralhook Rod", "Auric Rod",
            "Aurora Rod", "Avalanche Rod", "Azure Of Lagoon", "Bat Whisperer Rod", "Bellona's Waraxe", "Birthday Candle Rod",
            "Blazebringer Rod", "Bloomspire", "Bloomspire: Blooming Splendor", "Bloomspire: Slumbering Elegance", "Bloomspire: Twisted Toxins", "Bone Blade",
            "Boreal Rod", "Breeze Caster", "Brick Built Rod", "Brick Rod", "Brine-Infused Rod", "Brother's Rod",
            "Buddy Bond Rod", "Bunnybloom Caster", "Candy Cane Rod", "Carbon Rod", "Carrot Rod", "Celestial Rod",
            "Cerulean Fang Rod", "Challenger's Rod", "Champions Rod", "Christmas Tree Rod", "Cinder Block Rod", "Cinderstring",
            "Clickbait Caster", "Clover Rod", "Cookie Caster", "Coral Rod", "Cornucopia Rod", "Crew Rod",
            "Crimsonwrath", "Cryolash", "Crystalized Rod", "Cupid's Bow", "Cupid's Embrace", "Cusk Purger",
            "Dave Rod", "Daybreaker Rod", "Dead Man's Rod", "Decayed Rod", "Demon-Slayer", "Depthseeker Rod",
            "Destiny Rod", "Dreambreaker", "Dusekkar Rod", "Egg Rod", "Eidolon Rod", "Elder Mossripper",
            "Electric Guitar", "Ethereal Prism Rod", "Event Horizon Rod", "Fallen Rod", "Fallen Snowblade", "Fang of the Eclipse",
            "Fast Rod", "Firefly Rod", "Firework Rod", "Fischer's Rod", "Fischmas Rod", "Fish Photographer",
            "Fixer's Rod", "Fortune Rod", "Free Spirit Rod", "Friendly Rod", "Frog Rod", "Frost Warden Rod",
            "Frostfire Rod", "Fruitline", "Fungal Rod", "Gardenkeeper Rod", "Gingerbread Rod", "Great Dreamer Rod",
            "Great Rod of Oscar", "Hades' Soul-Scythe", "Haunted Rod", "Heaven's Rod", "Ice Warpers Rod", "Igneous Rupturer",
            "Jack-o-Blazer", "Jinglestar Rod", "Katana Rod", "Kings Rod", "Kraken Rod", "Krampus's Rod",
            "Krampus-Kutter", "Leprechaun Line", "Leviathan's Fang Rod", "Liberty-Line", "Lobster Rod", "Long Rod",
            "Lucid Rod", "Lucky Rod", "Luminous Rod", "Magma Rod", "Magnet Rod", "Marrow Rod",
            "Merchant Rod", "Merlin's Staff", "Meteoric Rod", "Microphone Rod", "Midas Rod", "Mission Specialist's Rod",
            "Moonlit Rod", "Mythical Rod", "Necrotic Rod", "New Years Rod", "No-Life Rod", "Nocturnal Rod",
            "North Pole", "North-Star Rod", "Northstar Line", "Olympian Godbreaker", "Original No-Life Rod", "Paintbrush",
            "Paleontologist's Rod", "Paper Fan Rod", "Patriot Rod", "Pen Rod", "Peppermint Rod", "Phoenix Rod",
            "Plaguereaver", "Plastic Rod", "Popsicle Rod", "Poseidon Rod", "Precision Rod", "Rapid Rod",
            "Reinforced Rod", "Relic Rod", "Resourceful Rod", "Riptide Rod", "Rod Of The Depths", "Rod Of The Eternal King",
            "Rod Of The Exalted One", "Rod Of The Forgotten Fang", "Rod Of The Zenith", "Rod Of Time", "Rod of the Cosmos", "Rose Rend",
            "Rose Rod", "SOULREAPER", "Santa's Miracle Rod", "Scalding Hook", "Scarlet Ravager", "Scarlet Spincaster Rod",
            "Scavenger Rod", "Scurvy Rod", "Seasons Rod", "Seraphic Rod", "Shady Rod", "Shamrock Rod",
            "Smurf Rod", "Sovereign Doombringer", "Spirit of the Forest", "Spiritbinder", "Splitbranch Twig", "Spooky Rod",
            "Steady Rod", "Steampunk Rod", "Stone Hammer", "Stone Rod", "Summit Rod", "Sunken Rod",
            "Superstar Rod", "Sweet-Stinger", "Tempest Rod", "Terrotrapper", "Test Rod", "The Boom Ball",
            "The Lost Rod", "Tidal Wave Rod", "Tidemourner", "Titanium Rod", "Toxic Spire Rod", "Toxinburst Rod",
            "Training Rod", "Treasure Rod", "Trident Rod", "Turkey-Leg Line", "Upside-Down Rod", "Verdant Shear Rod",
            "View Smasher", "Vinefang Rod", "Vineweaver Rod", "Volcanic Rod", "Voyager Rod", "Wicked Fang Rod",
            "Wildflower Rod", "Wind Elemental", "Wingkeeper", "Wisdom Rod", "Zeus Rod", "Zeus's Thundermaul"
        };

        private static readonly IReadOnlyList<RodProfile> CachedProfiles = BuildBuiltInProfiles();

        public static IReadOnlyList<RodProfile> GetBuiltInProfiles() { return CachedProfiles; }

        private static IReadOnlyList<RodProfile> BuildBuiltInProfiles()
        {
            var list = new List<RodProfile>(296)
            {
                P("ABYSSAL GODSEEKER", "Custom UI Skin", 0.1500, true, true, "Custom UI skin for Bellona's Waraxe.", 0x52442F, 0x2B2518, 0x000000, 0x241C14, 0x3C2C1C, 0x5B4223, 18, 0, 18, true),
                P("Amouria", "Custom UI Skin", 0.2000, true, true, "Custom UI skin for Olympian Godbreaker.", 0xD781BC, 0xFEEEF8, 0x000000, 0xFC6CC4, 0xFFFFFF, 0xFC84D4, 16, 0, 20, true),
                P("Angel's Minigame", "Custom UI Skin", 0.2000, true, true, "Angelic Custom UI skin for Olympian Godbreaker.", 0xBAB5B0, 0xE8E8E8, 0x000000, 0xFFFFFF, 0xF1F1F1, 0x000000, 16, 0, 16, true),
                P("AntiMatter", "Custom UI Skin", 0.2000, true, true, "AntiMatter Custom UI skin for Masterline Rod.", 0x0C0A0E, 0x101010, 0x000000, 0xF4D4EC, 0xECBCE4, 0x000000, 16, 0, 18, true),
                P("Apollo's Sunshot", "Custom UI Rod", 0.1000, true, true, "A bow of radiant light that rewards precision; each cast channels the sun's power, building into blazing shots that accelerate the hunt and burn through resistance.", 0x181010, 0xB3683B, 0x000000, 0x442B22, 0xEC8C44, 0xE8D35D, 18, 0, 18, true),
                new RodProfile { Name = "Astraeus Serenade", Category = "Custom UI Rod", ControlStat = 0.3000, HasCustomUi = true, HasWikiColors = true, Description = "Cosmic Custom UI rod with instant auto-reel support (gold/violet bordered bar & vertical fish target line).", TrackColor = 0x261E30, TargetLineColor = 0x8C7A82, ArrowColor = 0x000000, BoxColor1 = 0xDAC55C, BoxColor2 = 0xA059FF, BoxColor3 = 0x000000, TargetLineTolerance = 26, ArrowTolerance = 0, BoxColorTolerance = 26, UseContrastFallback = true, AdaptiveDimming = true, SkipShake = true, DetectionFps = 90 },
                P("Axe of Rhoads", "Custom UI Rod", 0.2500, true, true, "Over and under, in between the ups and downs...", 0x494844, 0x6F716D, 0x000000, 0x040000, 0x2C2C2C, 0x000000, 18, 0, 18, true),
                P("Bananade Serenade", "Custom UI Skin", 0.2000, true, true, "Banana-themed Custom UI skin for Lemonade Serenade.", 0xFADC74, 0x434B5B, 0x000000, 0xFFF8B5, 0xFFF8C3, 0x000000, 16, 0, 18, true),
                P("Beach Ball Rod", "Custom UI Rod", 0.0500, true, true, "A bouncy beach ball rod with a 10% chance for the Beach Ball mutation. Serves with +30 starting progress, and a ball bounces around the catch boosting progress speed.", 0xF4B47A, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 16, 0, 14, true),
                P("Berrynade Serenade", "Custom UI Skin", 0.2000, true, true, "Strawberry-themed Custom UI skin for Lemonade Serenade.", 0xF49EB4, 0x434B5B, 0x000000, 0xF5E1EC, 0xFFFFFF, 0xE9D2E6, 16, 0, 18, true),
                P("Bitter Bass", "Custom UI Skin", 0.0800, true, true, "Bittersweet Bundle Custom UI skin for Black Fairy.", 0x543838, 0xDBCAC0, 0x000000, 0x9B3F43, 0x5A1C20, 0x000000, 20, 0, 20, true),
                P("Blackout Crusher", "Custom UI Skin", 0.1000, true, true, "Beartrap Bundle Custom UI skin for Crew Rod.", 0x161616, 0x000000, 0x000000, 0x414141, 0x3B3B3B, 0x2C2C2C, 14, 0, 14, true),
                P("Blade Of Glorp", "Custom UI Rod", 0.0500, true, true, "A sharp Blade & friendly UFO crafted by Glorp harnesses the power of Lasers. Be careful, it is hot and will melt your hands if touched. [For @uhvanni]", 0x171B19, 0x556A3C, 0x000000, 0xAAE175, 0xC9F372, 0xB7E873, 16, 0, 18, true),
                P("Blueberry Serenade", "Custom UI Skin", 0.2000, true, true, "Blueberry-themed Custom UI skin for Lemonade Serenade.", 0xD8E4F8, 0x434B5B, 0x000000, 0x2F458E, 0x40559B, 0x243470, 16, 0, 20, true),
                new RodProfile { Name = "Castbound", Category = "Custom UI Rod", ControlStat = 0.1400, HasCustomUi = true, HasWikiColors = true, Description = "The culmination of a journey forged into the ultimate sword. [Model & VFX by: @emeraltrooper444 & @esmulambido]", TrackColor = 0x4E365A, TargetLineColor = 0x4B0F92, ArrowColor = 0x52B38A, BoxColor1 = 0x6EFFCB, BoxColor2 = 0x7C94FC, BoxColor3 = 0x000000, TargetLineTolerance = 22, ArrowTolerance = 8, BoxColorTolerance = 14, UseContrastFallback = true, AdaptiveDimming = true, DetectionFps = 90 },
                P("Cerebra", "Custom UI Rod", 0.2000, true, true, "Neon pink Custom UI rod with heartbeat line.", 0xFFC4E9, 0xFF449E, 0x000000, 0xFFFFFF, 0xFE009E, 0xFF88CC, 18, 0, 20, true),
                P("Cheeto Rod", "Custom UI Rod", -0.1000, true, true, "A cheese puff that spent too long at the bottom of a chip bag.", 0x8A4206, 0x434B5B, 0x000000, 0xFCA404, 0xFC8404, 0x000000, 16, 0, 18, true),
                P("Chrysalis", "Custom UI Rod", 0.1000, true, true, "Butterfly-themed pastel pink/lavender gradient Custom UI rod.", 0x0E0E16, 0x000000, 0x000000, 0xF3CEFA, 0xDCCDFA, 0xFFFFFF, 14, 0, 16, true),
                P("Creamsicle Rod", "Custom UI Rod", 0.0500, true, true, "Only obtainable during Fischfest 2; A frosty treat with a 25% chance to grant the Creamsicle mutation.", 0x496769, 0xE7A768, 0x000000, 0xD16518, 0xAC5424, 0x000000, 18, 0, 18, true),
                P("Crowbar", "Custom UI Rod", 0.1500, true, true, "insert metal pipe noise here", 0x0D0C12, 0x8B9292, 0x000000, 0x595959, 0x4C4C4C, 0x353535, 16, 0, 16, true),
                P("Darkheart", "Custom UI Rod", -0.1000, true, true, "It's darker than RGB(0,0,0) and it steals life from your enemies. What more is there to say.", 0x2F2F31, 0x585858, 0x000000, 0x131313, 0x080808, 0x000000, 16, 0, 14, true),
                P("Duskwire", "Custom UI Rod", -0.2000, true, true, "Intertwined with souls of the masses; a reminder that we are all human after all.", 0x030406, 0xFFFFFF, 0x000000, 0x2F2F2F, 0x1E1E1E, 0x000000, 14, 0, 14, true),
                P("Eardrum", "Custom UI Rod", 0.3000, true, true, "Is there no standard anymore?", 0x111115, 0xFFFFFF, 0x000000, 0x725744, 0x947C6C, 0x6E5442, 16, 0, 18, true),
                P("Experimental Rod", "Custom UI Rod", 0.1234, true, true, "Something seems off...", 0x040404, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 16, 0, 14, true),
                new RodProfile { Name = "Fabulous Rod", Category = "Custom UI Rod", ControlStat = 0.0000, HasCustomUi = true, HasWikiColors = true, Description = "As fabulous as possible! Actually, even more than that. [For @GreenResolve]", TrackColor = 0x1F1C1F, TargetLineColor = 0xE8C1D1, ArrowColor = 0xA695A4, BoxColor1 = 0xFFE3F5, BoxColor2 = 0xEBEEF9, BoxColor3 = 0xD0ADF8, TargetLineTolerance = 18, ArrowTolerance = 8, BoxColorTolerance = 20, UseContrastFallback = true, AdaptiveDimming = true, DetectionFps = 90 },
                new RodProfile { Name = "Flak Krakenling", Category = "Custom UI Skin", ControlStat = 0.1000, HasCustomUi = true, HasWikiColors = true, Description = "Halibut Harpoon mastery skin with dark-emerald control bar, black barbed harpoon target, and auto '!' harpoon dual-cover gimmick.", TrackColor = 0x1D324E, TargetLineColor = 0x040806, ArrowColor = 0x000000, BoxColor1 = 0x162B24, BoxColor2 = 0x145039, BoxColor3 = 0x000000, TargetLineTolerance = 18, ArrowTolerance = 0, BoxColorTolerance = 18, UseContrastFallback = true, AdaptiveDimming = true, DetectionFps = 90 },
                P("Flimsy Rod", "Custom UI Rod", 0.0000, true, true, "Quite the weak and unreliable rod. But, it can get the job done!", 0x272521, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                new RodProfile { Name = "Halibut Harpoon", Category = "Custom UI Rod", ControlStat = 0.1000, HasCustomUi = true, HasWikiColors = true, Description = "Supports both base indigo/purple and emerald skins, black barbed harpoon target lock, and auto '!' harpoon landing zone dual-cover.", TrackColor = 0x2A2675, TargetLineColor = 0x0B0B14, ArrowColor = 0x000000, BoxColor1 = 0x5348A0, BoxColor2 = 0x4A4194, BoxColor3 = 0x000000, TargetLineTolerance = 18, ArrowTolerance = 0, BoxColorTolerance = 18, UseContrastFallback = true, AdaptiveDimming = true, DetectionFps = 90 },
                P("Lemonade Serenade", "Custom UI Rod", 0.2000, true, true, "Warm wood-brown track with lemon-yellow to golden-orange control bar.", 0x633715, 0x434B5B, 0x000000, 0xFFDA5E, 0xF8B828, 0xFFE062, 16, 0, 20, true),
                P("Maelstrom", "Custom UI Rod", 0.1500, true, true, "Only obtainable during Fischmas; A glacial bow of overwhelming power, capable of locking the sea in its grasp...", 0x16171E, 0x505671, 0x000000, 0xA3ADFF, 0xC4D2FF, 0xB2BDFF, 16, 0, 18, true),
                new RodProfile { Name = "Masterline Rod", Category = "Custom UI Rod", ControlStat = 0.2000, HasCustomUi = true, HasWikiColors = true, Description = "Only granted to truly dedicated Fischers; A true masterpiece, no catch is too strong for the Masterline...", TrackColor = 0xB8B0A0, TargetLineColor = 0xFFFFFF, ArrowColor = 0x45DCED, BoxColor1 = 0xFFECC5, BoxColor2 = 0xC1FBF9, BoxColor3 = 0x000000, TargetLineTolerance = 10, ArrowTolerance = 8, BoxColorTolerance = 14, UseContrastFallback = true, AdaptiveDimming = true, DetectionFps = 90 },
                P("MiguRod", "Custom UI Rod", 0.1010, true, true, "A joke, that fulfilled its dream!", 0xDC4754, 0xBF9474, 0x000000, 0xF4BB8B, 0xE19250, 0xFADEB7, 18, 0, 20, true),
                P("Nates Blade", "Custom UI Rod", 0.0000, true, true, "A sword wielded by the one and only Nate The human. Created by Nates father, out of Kee-Oths Blood. [For @Woozynate]", 0x290000, 0xFFDF3E, 0x000000, 0xAF2727, 0x881818, 0x650303, 22, 0, 18, true),
                P("Nevermoor", "Custom UI Rod", 0.2000, true, true, "Deep midnight-navy track with luminous cyan-lavender control bar and indigo fish target line.", 0x0A1229, 0x344671, 0x000000, 0xA0E4FF, 0xFEFEFF, 0xA3DFFF, 10, 0, 18, true),
                P("Nico's Yarncaster", "Custom UI Rod", 0.1000, true, true, "a kitty who trots by your side and sneakily snags extra fish when you're not looking! [extra power with clownfish cat toy!]", 0xC3A4A0, 0xFC8CA4, 0x000000, 0x95ACB9, 0xC4BCDC, 0xF4D8DC, 18, 0, 20, true),
                P("NilCaster", "Custom UI Rod", 0.1010, true, true, "oops my data corrupt", 0x001600, 0x00FE00, 0x000000, 0x002900, 0x00C800, 0x000000, 18, 0, 18, true),
                P("Noctone", "Custom UI Rod", 0.2500, true, true, "Wherever we end up; Know that you've made your mark...", 0x171821, 0x171719, 0x000000, 0xCC973B, 0xE8AF4D, 0xAC7A28, 16, 0, 18, true),
                new RodProfile { Name = "Onirifalx", Category = "Custom UI Rod", ControlStat = 0.1700, HasCustomUi = true, HasWikiColors = true, Description = "Tempered in dreams and sharpened by peril, the Onirifalx reaps catches with unrivaled speed for those who can hold their ground. [For @animepunk]", TrackColor = 0x121212, TargetLineColor = 0x000000, ArrowColor = 0x000000, BoxColor1 = 0xB4DEF6, BoxColor2 = 0x6689B5, BoxColor3 = 0x000000, TargetLineTolerance = 8, ArrowTolerance = 0, BoxColorTolerance = 10, UseContrastFallback = false, AdaptiveDimming = true, DetectionFps = 90 },
                P("Polaris Serenade", "Custom UI Rod", 0.4000, true, true, "Teal track with wide bright-white control bar and vibrant cyan fish target line.", 0x165C71, 0x29CAF5, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 16, 0, 14, true),
                P("Pool Noodle Rod", "Custom UI Rod", 0.0500, true, true, "Only obtainable during Fischfest 2; A floppy foam companion with a 15% chance to leave your fish Splashed.", 0x346094, 0x2E5283, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 16, 0, 14, true),
                P("Poseidon's Lance", "Custom UI Rod", 0.0000, true, true, "A tide-commanding lance that calls crashing waves and crushing force upon its prey, pinning even the strongest fish in place beneath overwhelming pressure.", 0x030303, 0x434B5B, 0x000000, 0xF1F1F1, 0x73C3F4, 0xC0E2F1, 16, 0, 18, true),
                P("Rainbow Cluster Rod", "Custom UI Rod", 0.0000, true, true, "Enhanced by the Rainbow energy! (20% chance for Rainbow mutation) Rainbow weather grants a 35% chance for the Rainbow mutation & +50% Progress Speed", 0x161617, 0xEAEAEA, 0x000000, 0xF48F8A, 0xE1BA8E, 0x6EC8E8, 14, 0, 18, true),
                P("Requiem", "Custom UI Rod", 0.1000, true, true, "A solemn staff that sings with arcane finality; measured strikes bring reward, but reckless hands invite erasure...", 0x050506, 0x174537, 0x000000, 0x319073, 0x22624F, 0x359E7E, 16, 0, 18, true),
                P("Sanguine Spire", "Custom UI Rod", 0.1250, true, true, "i am emo rod!", 0x060304, 0x5F4A49, 0x000000, 0x4D0000, 0x2A0000, 0x000000, 16, 0, 16, true),
                P("Silly Fun Happy Rod", "Custom UI Rod", -0.0100, true, true, ":P [@newandreformedlyth]", 0x020304, 0x434B5B, 0x000000, 0xFFFF00, 0xFCFC04, 0x000000, 16, 0, 16, true),
                P("Snowman Rod", "Custom UI Rod", 0.0500, true, true, "Only obtainable during Fischmas; Rolled from fresh powder with a carrot to spare.", 0x4A7096, 0xC4D7EA, 0x000000, 0xF2F8FF, 0xFFFFFF, 0xCCDCEC, 16, 0, 16, true),
                new RodProfile { Name = "Stellarwave Melody", Category = "Custom UI Rod", ControlStat = 0.1000, HasCustomUi = true, HasWikiColors = true, Description = "Astral Custom UI rod with pastel cyan-pink-lavender gradient bar, white note target lock, and automatic 12-sign Zodiac Wheel solver.", TrackColor = 0x160918, TargetLineColor = 0xF0F0F8, ArrowColor = 0x000000, BoxColor1 = 0x9EC6DA, BoxColor2 = 0xC87DAA, BoxColor3 = 0x6A5492, TargetLineTolerance = 20, ArrowTolerance = 0, BoxColorTolerance = 24, UseContrastFallback = true, AdaptiveDimming = true, DetectionFps = 90 },
                P("Sword of Darkness", "Custom UI Rod", -0.1700, true, true, "Dare to reach out your hand into the darkness, to pull another hand into the dark from the light. [Black Market Exclusive]", 0x060606, 0x757141, 0x000000, 0x23221E, 0x292822, 0x000000, 16, 0, 14, true),
                P("Thalassar's Ruin", "Custom UI Rod", -0.2000, true, true, "A trident of ancient collapse, lashing the ocean in brutal bursts and dragging forgotten prey from the abyssal fog...", 0x020304, 0x909090, 0x000000, 0x5B2626, 0x3E1B1B, 0x602929, 16, 0, 16, true),
                P("Wingripper", "Custom UI Rod", 0.2200, true, true, "name a few dimensions we can flow between with no obstructions, another timeline.", 0x060606, 0x69706F, 0x000000, 0x262626, 0x1D1D1D, 0x000000, 16, 0, 14, true),
                P("Evil Pitchfork", "Custom UI Rod", -0.1000, true, true, "Cursed by the Deep Below, this twisted trident tempts fate with unnatural fortune. 50% chance to gain 5x your fish's base value, occasionally twisting the gain.", 0x1E2028, 0x671515, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Luminescent Oath", "Custom UI Rod", 0.1000, true, true, "Forged from the radiant crystals of the Luminescent Cavern, this blade hums with sealed brilliance; its true power is seemingly forbidden from awakening...", 0x1E2028, 0x434B5B, 0x000000, 0xF1F1F1, 0x0000FF, 0x000000, 14, 0, 16, true),
                P("Ruinous Oath", "Custom UI Rod", 0.0800, true, true, "Born from radiant crystals scorched by crimson fury, this blade blazes with unbound strength; its power no longer knows restraint...", 0x1E2028, 0x434B5B, 0x000000, 0xF1F1F1, 0xFF0000, 0x000000, 14, 0, 16, true),
                P("Black Fairy", "Custom UI Rod", 0.0800, true, false, "a touch of nature...", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Boglin Branch", "Custom UI Rod", 0.0500, true, false, "Only obtainable during FischFright 3; A twisted, swamp-born bough that exudes mischievous goblin favor, ensnaring unsuspecting prey with unpredictable traps.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Chasm-Stalker", "Custom UI Rod", 0.3000, true, false, "Whispers of the forgotten trenches cling to its spine, binding the line to the suffocating depths below.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("D.R.E.D.", "Custom UI Rod", 0.2200, true, false, "The Dimensional Retrieval & Extraction Device is created for those who push the limits of technology and fishing.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Doomsekkar Rod", "Custom UI Rod", 0.1000, true, false, "Only obtainable during FischFright 3; Haunted by the baneless spirit of Matt Dusek; this rod is haunted with a ethereal blaze...", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Dutchman's Rod", "Custom UI Rod", 0.1000, true, false, "Only obtainable during FischFright 3; A spectral relic pulled straight from Davy Jones' locker.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Eldritch Rod", "Custom UI Rod", 0.0500, true, false, "Only obtainable during FischFright 3; A pulsating artifact woven from forbidden cosmic dread.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Fangsplitter", "Custom UI Rod", 0.2200, true, false, "Bat-themed Custom UI rod.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Floatie Rod", "Custom UI Rod", 0.0500, true, false, "Only obtainable during Fischfest 2; An inflatable buoy with a 10% chance for the Floatie mutation.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Frostbane Rod", "Custom UI Rod", 0.0500, true, false, "An unwieldy blade laced with frost magic, its true power dormant; until the darkest cold deepens.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Hammyshork", "Custom UI Rod", 0.1500, true, false, "Shark-themed Custom UI rod.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Lullaby", "Custom UI Rod", 0.2500, true, false, "A fool found a companion in Hawaii..", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Milk Rod", "Custom UI Rod", 0.2500, true, false, "Only obtainable during Fischmas 3; Obliterate fish with a huge milk carton on a stick.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Noiseform", "Custom UI Rod", 0.0000, true, false, "It's so loud in here.. Music By DM Dokuro", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Nutcracker Caster", "Custom UI Rod", 0.1000, true, false, "Only obtainable during Fischmas; A jolly wooden soldier who cracks down on the hooked fish every 8 seconds.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Omniscient Spinecaster", "Custom UI Rod", 0.0500, true, false, "Only obtainable during FischFright 3; A spine-chilling vertebral cast imbued with all-seeing omniscience.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Oppressor", "Custom UI Rod", 0.1000, true, false, "A Resurgence of Chaos and Perfection. [Music: DM Dokuro]", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Part", "Custom UI Rod", 0.0000, true, false, "instance.new(\"Part\",workspace)", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Pinion's Aria", "Custom UI Rod", 0.0000, true, true, "All together, resonate once more. (Pastel cyan-lavender track, mint-emerald on-target bar, white wing target line.)", 0x9AC8E8, 0xF2F8FF, 0x000000, 0x7CE8BE, 0xE8EEF8, 0xC8B8F0, 20, 0, 22, true),
                P("Random Rod", "Custom UI Rod", 0.1000, true, false, "?", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Record Breaker", "Custom UI Rod", 0.2200, true, false, "A rod built to break records. Line up the notch on the spinning vinyl to build up and get Locked In.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Remembrance", "Custom UI Rod", -0.1000, true, false, "A Violin entwined with both the sorrow of those who live and the paradise of those who have left.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Rod of the Singularity", "Custom UI Rod", 0.0800, true, false, "Worlds Collide.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Sand Castle Caster", "Custom UI Rod", 0.0500, true, false, "Only obtainable during Fischfest; A crafted beachcomber's rod with a 20% chance for the Sandy mutation.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Soulseamed Felina", "Custom UI Rod", 0.0000, true, false, "Your new friend.. once lonely, now blessed with your company <3", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Starshell Rod", "Custom UI Rod", 0.1000, true, false, "Only obtainable during Fischfest 2; Captain Conch's prized rod.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Sword of Light", "Custom UI Rod", 0.1700, true, false, "Who is more foolish, the child afraid of the dark or the man afraid of the light? [Black Market Exclusive]", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Tiki Rod", "Custom UI Rod", 0.0500, true, false, "Only obtainable during Fischfest 2; A carved island totem with a 30% chance to bless fish with Tiki style.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Tranquility Rod", "Custom UI Rod", 0.1500, true, false, "A serene flute-shaped rod that replaces the fishing bar with a 4-lane vertical rhythm game (D/F/J/K).", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Tryhard Rod", "Custom UI Rod", -0.3700, true, false, "Every cast is a challenge. Every catch, a victory. -RoReddo [Controlled/Herculean Enchant REQUIRED]", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Verdant Oath", "Custom UI Rod", 0.1000, true, false, "Forged where ancient roots coil through sacred soil, this blade breathes with the quiet will of the wild.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Webweaver Rod", "Custom UI Rod", 0.0300, true, false, "Only obtainable during FischFright 3; A terrifying web-spun creation.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true),
                P("Xorcist", "Custom UI Rod", 0.0800, true, false, "Static builds as the fish thrashes and the crowd grows. When the bar fills it slashes in an X.", 0x26282E, 0x434B5B, 0x000000, 0xF1F1F1, 0xFFFFFF, 0x000000, 14, 0, 14, true)
            };
            foreach (string name in StandardRodNames)
            {
                list.Add(new RodProfile { Name = name, Category = "Standard Rod", HasCustomUi = false });
            }
            return list.AsReadOnly();
        }

        public static IReadOnlyList<string> GetStandardRodNames()
        {
            return System.Array.AsReadOnly(StandardRodNames);
        }
    }
}
