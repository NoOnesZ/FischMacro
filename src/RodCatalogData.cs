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
            var list = new List<RodProfile>(294)
            {
                P("ABYSSAL GODSEEKER", "Custom UI Skin", 0.1500, true, true, "Custom UI skin for Bellona's Waraxe.", 0x8A5A1E, 0xF2AE4E, 0x848587, 0x241C14, 0x3C2C1C, 0x7C4C1C, 14, 8, 14, true),
                P("Amouria", "Custom UI Skin", 0.2000, true, true, "Custom UI skin for Olympian Godbreaker.", 0xD28ABA, 0xFFFFFF, 0x848587, 0xFC84D4, 0xFC6CC4, 0xFCE4F4, 14, 8, 14, true),
                P("Angel's Minigame", "Custom UI Skin", 0.2000, true, true, "Angelic Custom UI skin for Olympian Godbreaker.", 0x020202, 0x565351, 0x848587, 0xF1F1F1, 0xF1F1F1, 0x000000, 14, 8, 14, true),
                P("AntiMatter", "Custom UI Skin", 0.2000, true, true, "AntiMatter Custom UI skin for Masterline Rod.", 0x060606, 0x101010, 0x848587, 0xF4D4EC, 0xECBCE4, 0x141414, 14, 8, 14, true),
                P("Apollo's Sunshot", "Custom UI Rod", 0.1000, true, true, "A bow of radiant light that rewards precision; each cast channels the sun's power, building into blazing shots that accelerate the hunt and burn through resistance.", 0x1E1212, 0xE8D35D, 0x848587, 0x442C24, 0x5C3C2C, 0xEC8C44, 14, 8, 14, true),
                new RodProfile { Name = "Astraeus Serenade", Category = "Custom UI Rod", ControlStat = 0.3000, HasCustomUi = true, HasWikiColors = true, Description = "Cosmic Custom UI rod with instant auto-reel support (gold/violet bordered bar & vertical fish target line).", TrackColor = 0x261E30, TargetLineColor = 0x8C7A82, ArrowColor = 0x000000, BoxColor1 = 0xDAC55C, BoxColor2 = 0xA059FF, BoxColor3 = 0x000000, TargetLineTolerance = 26, ArrowTolerance = 0, BoxColorTolerance = 26, UseContrastFallback = true, AdaptiveDimming = true, SkipShake = true, DetectionFps = 90 },
                P("Axe of Rhoads", "Custom UI Rod", 0.2500, true, true, "Over and under, in between the ups and downs...", 0x060606, 0x737170, 0x848587, 0x2C2C2C, 0x444444, 0x000000, 14, 8, 14, true),
                P("Bananade Serenade", "Custom UI Skin", 0.2000, true, true, "Banana-themed Custom UI skin for Lemonade Serenade.", 0x060606, 0xFFD95E, 0x848587, 0xFCDC5C, 0xECBC2C, 0x846404, 14, 8, 14, true),
                P("Beach Ball Rod", "Custom UI Rod", 0.0500, true, true, "A bouncy beach ball rod with a 10% chance for the Beach Ball mutation. Serves with +30 starting progress, and a ball bounces around the catch boosting progress speed every time ...", 0xF6BA7E, 0x434B5B, 0x848587, 0xF4F4F4, 0x848484, 0x444C5C, 14, 8, 14, true),
                P("Berrynade Serenade", "Custom UI Skin", 0.2000, true, true, "Strawberry-themed Custom UI skin for Lemonade Serenade.", 0xF6EAEA, 0xE1C6DE, 0x848587, 0x040404, 0xFCACB4, 0xC494BC, 14, 8, 14, true),
                P("Bitter Bass", "Custom UI Skin", 0.0800, true, true, "Bittersweet Bundle Custom UI skin for Black Fairy.", 0xA2A2A2, 0x5F5853, 0x848587, 0x040404, 0x8C8C8C, 0x747474, 14, 8, 14, true),
                P("Blackout Crusher", "Custom UI Skin", 0.1000, true, true, "Beartrap Bundle Custom UI skin for Crew Rod.", 0x1E1E1E, 0x000000, 0x848587, 0x3C3C3C, 0x4C4C4C, 0x2C2C2C, 14, 8, 14, true),
                P("Blade Of Glorp", "Custom UI Rod", 0.0500, true, true, "A sharp Blade & friendly UFO crafted by Glorp harnesses the power of Lasers. Be careful, it is hot and will melt your hands if touched. [For @uhvanni]", 0x1E1E1E, 0x556A3C, 0x848587, 0xCCF474, 0xACE474, 0x84A464, 14, 8, 14, true),
                P("Blueberry Serenade", "Custom UI Skin", 0.2000, true, true, "Blueberry-themed Custom UI skin for Lemonade Serenade.", 0x060606, 0xDDE0EA, 0x848587, 0x6484F4, 0x5474E4, 0x24243C, 14, 8, 14, true),
                new RodProfile { Name = "Castbound", Category = "Custom UI Rod", ControlStat = 0.1400, HasCustomUi = true, HasWikiColors = true, Description = "The culmination of a journey forged into the ultimate sword. [Model & VFX by: @emeraltrooper444 & @esmulambido]", TrackColor = 0x4E365A, TargetLineColor = 0x4B0F92, ArrowColor = 0x52B38A, BoxColor1 = 0x6EFFCB, BoxColor2 = 0x7C94FC, BoxColor3 = 0x000000, TargetLineTolerance = 22, ArrowTolerance = 8, BoxColorTolerance = 12, UseContrastFallback = true, AdaptiveDimming = true, DetectionFps = 90 },
                P("Cerebra", "Custom UI Rod", 0.2000, true, true, "â¤ï¸", 0x060606, 0xFFFFFF, 0x848587, 0xFC049C, 0xFCFCFC, 0x7C044C, 14, 8, 14, true),
                P("Cheeto Rod", "Custom UI Rod", -0.1000, true, true, "A cheese puff that spent too long at the bottom of a chip bag. This dust never washes off, the grip is greasy, and snacks occasionally fall from the sky. Carbon swears it's a co...", 0x8A4206, 0x434B5B, 0x848587, 0xFCA404, 0x444C5C, 0xFC8404, 14, 8, 14, true),
                P("Chrysalis", "Custom UI Rod", 0.1000, true, true, "ðŸ¡", 0x121212, 0x000000, 0x000000, 0xEBADF6, 0xC4ACF4, 0x000000, 8, 0, 10, false),
                P("Creamsicle Rod", "Custom UI Rod", 0.0500, true, true, "Only obtainable during Fischfest 2; A frosty treat with a 25% chance to grant the Creamsicle mutation. The bar turns slippery, and fish slowly freeze while held -- freeze one fu...", 0xC6721E, 0xD38D3D, 0x848587, 0xAC5424, 0x040404, 0x141414, 14, 8, 14, true),
                P("Crowbar", "Custom UI Rod", 0.1500, true, true, "insert metal pipe noise here", 0x120612, 0x868C8B, 0x848587, 0x5C5C5C, 0x4C4C4C, 0x343434, 14, 8, 14, true),
                P("Darkheart", "Custom UI Rod", -0.1000, true, true, "It's darker than RGB(0,0,0) and it steals life from your enemies. What more is there to say.", 0x060612, 0xF7F7F7, 0x848587, 0xF1F1F1, 0xF1F1F1, 0x000000, 14, 8, 14, true),
                P("Duskwire", "Custom UI Rod", -0.2000, true, true, "Intertwined with souls of the masses; a reminder that we are all human after all.", 0x060606, 0xFFFFFF, 0x000000, 0x2F2F2F, 0x141418, 0x000000, 10, 0, 10, false),
                P("Eardrum", "Custom UI Rod", 0.3000, true, true, "Is there no standard anymore?", 0x121212, 0xFFFFFF, 0x848587, 0x644C3C, 0x947C6C, 0x7C5C4C, 14, 8, 14, true),
                P("Experimental Rod", "Custom UI Rod", 0.1234, true, true, "Something seems off...", 0x060606, 0xF1F1F1, 0x848587, 0xF4F4F4, 0x646464, 0x8CA4BC, 14, 8, 14, true),
                new RodProfile { Name = "Fabulous Rod", Category = "Custom UI Rod", ControlStat = 0.0000, HasCustomUi = true, HasWikiColors = true, Description = "As fabulous as possible! Actually, even more than that. [For @GreenResolve]", TrackColor = 0x1F1C1F, TargetLineColor = 0xE8C1D1, ArrowColor = 0xA695A4, BoxColor1 = 0xFFE3F5, BoxColor2 = 0xEBEEF9, BoxColor3 = 0xD0ADF8, TargetLineTolerance = 18, ArrowTolerance = 8, BoxColorTolerance = 20, UseContrastFallback = true, AdaptiveDimming = true, DetectionFps = 90 },
                P("Flimsy Rod", "Custom UI Rod", 0.0000, true, true, "Quite the weak and unreliable rod. But, it can get the job done!", 0xF6F6F6, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Halibut Harpoon", "Custom UI Rod", 0.1000, true, true, "RIP TotalBiscuit<br>Music @DM Dokuro<br>Animations @3lud_e<br>Textures @EmeraldTrooper<br>Programming @Layla<br>Model @Migura<br>VFX @RRmarr<br>UI @Luneth", 0x2A2A72, 0x080809, 0x848587, 0x544CA4, 0x3C3474, 0x0C0C0C, 14, 8, 14, true),
                P("Lemonade Serenade", "Custom UI Rod", 0.2000, true, true, "ðŸ‹ðŸ’«", 0x02DE5A, 0x434B5B, 0x848587, 0xF1F1F1, 0xF1F1F1, 0x000000, 14, 8, 14, true),
                P("Maelstrom", "Custom UI Rod", 0.1500, true, true, "Only obtainable during Fischmas; A glacial bow of overwhelming power, capable of locking the sea in its grasp...", 0x121E1E, 0x515671, 0x848587, 0xCCDCFC, 0xA4ACFC, 0xB4C4FC, 14, 8, 14, true),
                new RodProfile { Name = "Masterline Rod", Category = "Custom UI Rod", ControlStat = 0.2000, HasCustomUi = true, HasWikiColors = true, Description = "Only granted to truly dedicated Fischers; A true masterpiece, no catch is too strong for the Masterline...", TrackColor = 0xDED2BA, TargetLineColor = 0xFFFFFF, ArrowColor = 0x45DCED, BoxColor1 = 0xFFECC5, BoxColor2 = 0xC1FBF9, BoxColor3 = 0x000000, TargetLineTolerance = 10, ArrowTolerance = 8, BoxColorTolerance = 12, UseContrastFallback = true, AdaptiveDimming = true, DetectionFps = 90 },
                P("MiguRod", "Custom UI Rod", 0.1010, true, true, "A joke, that fulfilled its dream!", 0xDE4E5A, 0xFBE1BB, 0x848587, 0xFCDCB4, 0xF4C48C, 0xE49C5C, 14, 8, 14, true),
                P("Nates Blade", "Custom UI Rod", 0.0000, true, true, "A sword wielded by the one and only Nate The human. Created by Nates father, out of Kee-Oths Blood. [For @Woozynate]", 0x2A0606, 0xFFDF3E, 0x848587, 0xAC2424, 0x6C0404, 0xFCDC3C, 14, 8, 14, true),
                P("Nico's Yarncaster", "Custom UI Rod", 0.1000, true, true, "a kitty who trots by your side and sneakily snags extra fish when you're not looking! [extra power with clownfish cat toy!]", 0xC6A2A2, 0xD1899C, 0x848587, 0x94ACBC, 0xC4BCDC, 0xFC8CA4, 14, 8, 14, true),
                P("NilCaster", "Custom UI Rod", 0.1010, true, true, "oops my data corrupt", 0x061206, 0x00FF00, 0x848587, 0x040404, 0x042404, 0x000000, 14, 8, 14, true),
                P("Noctone", "Custom UI Rod", 0.2500, true, true, "Wherever we end up; Know that you've made your mark...", 0x121212, 0x171819, 0x848587, 0xECB454, 0xDCA444, 0xAC7C2C, 14, 8, 14, true),
                new RodProfile { Name = "Onirifalx", Category = "Custom UI Rod", ControlStat = 0.1700, HasCustomUi = true, HasWikiColors = true, Description = "Tempered in dreams and sharpened by peril, the Onirifalx reaps catches with unrivaled speed for those who can hold their ground. [For @animepunk]", TrackColor = 0x121212, TargetLineColor = 0x000000, ArrowColor = 0x000000, BoxColor1 = 0xB4DEF6, BoxColor2 = 0x6689B5, BoxColor3 = 0x000000, TargetLineTolerance = 8, ArrowTolerance = 0, BoxColorTolerance = 10, UseContrastFallback = false, AdaptiveDimming = true, DetectionFps = 90 },
                P("Polaris Serenade", "Custom UI Rod", 0.4000, true, true, "ðŸ’«", 0xF6F6F6, 0x29CAF5, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Pool Noodle Rod", "Custom UI Rod", 0.0500, true, true, "Only obtainable during Fischfest 2; A floppy foam companion with a 15% chance to leave your fish Splashed, and a big boost to progress speed at the Fischfest 2 location and duri...", 0x365A96, 0x335D90, 0x848587, 0xF4F4F4, 0x848484, 0x8CB4D4, 14, 8, 14, true),
                P("Poseidon's Lance", "Custom UI Rod", 0.0000, true, true, "A tide-commanding lance that calls crashing waves and crushing force upon its prey, pinning even the strongest fish in place beneath overwhelming pressure.", 0x060606, 0xF1F1F1, 0x848587, 0xF4F4F4, 0x74C4F4, 0x848484, 14, 8, 14, true),
                P("Rainbow Cluster Rod", "Custom UI Rod", 0.0000, true, true, "Enhanced by the Rainbow energy! (20% chance for Rainbow mutation) Rainbow weather grants a 35% chance for the Rainbow mutation & +50% Progress Speed", 0x121212, 0xEAEAEA, 0x000000, 0xF48F8A, 0x9470BB, 0x6EC8E8, 10, 0, 14, false),
                P("Requiem", "Custom UI Rod", 0.1000, true, true, "A solemn staff that sings with arcane finality; measured strikes bring reward, but reckless hands invite erasure...", 0x060606, 0x0F2921, 0x040404, 0x30836A, 0x2C7C64, 0x1C5444, 12, 6, 12, true),
                P("Sanguine Spire", "Custom UI Rod", 0.1250, true, true, "i am emo rod!", 0x060606, 0x44110F, 0x000000, 0x540000, 0x220000, 0x000000, 10, 0, 10, false),
                P("Silly Fun Happy Rod", "Custom UI Rod", -0.0100, true, true, ":P<br>[@newandreformedlyth]", 0x060606, 0x434B5B, 0x848587, 0xFCFC04, 0x848484, 0x444C5C, 14, 8, 14, true),
                P("Snowman Rod", "Custom UI Rod", 0.0500, true, true, "Only obtainable during Fischmas; Rolled from fresh powder with a carrot to spare. Some say a little patience mid-catch builds a new friend. All fish have a 25% chance to be Snow...", 0x4E7296, 0x8FADD0, 0x848587, 0xF4FCFC, 0xCCDCEC, 0x84A4CC, 14, 8, 14, true),
                P("Sword of Darkness", "Custom UI Rod", -0.1700, true, true, "Dare to reach out your hand into the darkness, to pull another hand into the dark from the light. <br />[Black Market Exclusive]", 0x060606, 0x000000, 0x000000, 0x171716, 0x2A2A28, 0x000000, 8, 0, 10, false),
                P("Thalassar's Ruin", "Custom UI Rod", -0.2000, true, true, "A trident of ancient collapse, lashing the ocean in brutal bursts and dragging forgotten prey from the abyssal fog...", 0x060606, 0x8E8E8E, 0x848587, 0x6C2C2C, 0x3C1C1C, 0x542424, 14, 8, 14, true),
                P("Wingripper", "Custom UI Rod", 0.2200, true, true, "name a few dimensions we can flow between with no obstructions, another timeline.", 0x060606, 0x707777, 0x000000, 0x151515, 0x262626, 0x000000, 14, 0, 10, false),
                P("Evil Pitchfork", "Custom UI Rod", -0.1000, true, true, "Cursed by the Deep Below, this twisted trident tempts fate with unnatural fortune. 50% chance to gain 5Ã— your fish's base value, occasionally twisting the gain. 25% chance to su...", 0x1E2028, 0x671515, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Luminescent Oath", "Custom UI Rod", 0.1000, true, true, "Forged from the radiant crystals of the Luminescent Cavern, this blade hums with sealed brilliance; its true power is seemingly forbidden from awakening...", 0x1E2028, 0x434B5B, 0x848587, 0xF1F1F1, 0x0000FF, 0x000000, 10, 6, 12, false),
                P("Ruinous Oath", "Custom UI Rod", 0.0800, true, true, "Born from radiant crystals scorched by crimson fury, this blade blazes with unbound strength; its power no longer knows restraint...", 0x1E2028, 0x434B5B, 0x848587, 0xF1F1F1, 0xFF0000, 0x000000, 10, 6, 12, false),
                P("Black Fairy", "Custom UI Rod", 0.0800, true, false, "a touch of nature...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Boglin Branch", "Custom UI Rod", 0.0500, true, false, "Only obtainable during FischFright 3;<br>A twisted, swamp-born bough that exudes mischievous goblin favor, ensnaring unsuspecting prey with unpredictable traps.", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Chasm-Stalker", "Custom UI Rod", 0.3000, true, false, "Whispers of the forgotten trenches cling to its spine, binding the line to the suffocating depths below. With every steady haul, the waters churn into a desperate vortex, trappi...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("D.R.E.D.", "Custom UI Rod", 0.2200, true, false, "The Dimensional Retrieval & Extraction Device is created for those who push the limits of technology and fishing.", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Doomsekkar Rod", "Custom UI Rod", 0.1000, true, false, "Only obtainable during FischFright 3;<br>Haunted by the baneless spirit of Matt Dusek; this rod is haunted with a ethereal blaze...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Dutchman's Rod", "Custom UI Rod", 0.1000, true, false, "Only obtainable during FischFright 3;<br>A spectral relic pulled straight from Davy Jones' locker; it drifts through the veil, periodically summoning phantom catches draped in D...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Eldritch Rod", "Custom UI Rod", 0.0500, true, false, "Only obtainable during FischFright 3;<br>A pulsating artifact woven from forbidden cosmic dread; piercing the waters with eldritch thorns and inflicting unholy curses upon its c...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Fangsplitter", "Custom UI Rod", 0.2200, true, false, "ðŸ¦‡", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Floatie Rod", "Custom UI Rod", 0.0500, true, false, "Only obtainable during Fischfest 2; An inflatable buoy with a 10% chance for the Floatie mutation. The minigame slowly floats upward with progress -- and every form of progress ...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Frostbane Rod", "Custom UI Rod", 0.0500, true, false, "An unwieldy blade laced with frost magic, its true power dormant; until the darkest cold deepens, unlocking a surge of strength few can withstand", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Hammyshork", "Custom UI Rod", 0.1500, true, false, "ðŸ¦ˆ", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Lullaby", "Custom UI Rod", 0.2500, true, false, "A fool found a companion in Hawaii..", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Milk Rod", "Custom UI Rod", 0.2500, true, false, "Only obtainable during Fischmas 3; Obliterate fish with a huge milk carton on a stick.", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Noiseform", "Custom UI Rod", 0.0000, true, false, "It's so loud in here..<br>Music By DM Dokuro", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Nutcracker Caster", "Custom UI Rod", 0.1000, true, false, "Only obtainable during Fischmas;<br>A jolly wooden soldier who is always happy to lend a jaw! Every 8 seconds he cracks down on the hooked fish, stunning it and granting +15% pr...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Omniscient Spinecaster", "Custom UI Rod", 0.0500, true, false, "Only obtainable during FischFright 3;<br>A spine-chilling vertebral cast imbued with all-seeing omniscience, piercing the veil of the unknown depths.", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Oppressor", "Custom UI Rod", 0.1000, true, false, "A Resurgence of Chaos and Perfection.<br>[Music: DM Dokuro]", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Part", "Custom UI Rod", 0.0000, true, false, "instance.new(\"Part\",workspace)", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Pinion's Aria", "Custom UI Rod", 0.0000, true, false, "All together, resonate once more.", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Random Rod", "Custom UI Rod", 0.1000, true, false, "?", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Record Breaker", "Custom UI Rod", 0.2200, true, false, "A rod built to break records. Line up the notch on the spinning vinyl to build up and get Locked In, buffing you and every angler nearby.", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Remembrance", "Custom UI Rod", -0.1000, true, false, "A Violin entwined with both the sorrow of those who live and the paradise of those who have left. Butterflies seem particularly attracted to the music that plays. Face the Fear,...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Rod of the Singularity", "Custom UI Rod", 0.0800, true, false, "Worlds Collide.", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Sand Castle Caster", "Custom UI Rod", 0.0500, true, false, "Only obtainable during Fischfest; A crafted beachcomber's rod with a 20% chance for the Sandy mutation. Hold to charge the a meter mid-catch -- fill it to bury the fish in a san...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Soulseamed Felina", "Custom UI Rod", 0.0000, true, false, "Your new friend.. once lonely, now blessed with your company <3", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Starshell Rod", "Custom UI Rod", 0.1000, true, false, "Only obtainable during Fischfest 2; Captain Conch's prized rod, with a 20% chance for Starshell and a 10% chance for any natural Fischfest 2 mutation. Shells and starfish drop m...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Stellarwave Melody", "Custom UI Rod", 0.1000, true, false, "Stars, Constellations & Zodiacs going round & round - in circles <br> Concept/Model: Illusion <br> VFX: Error <br> Animations: Elude <br> Random Kid: Tawou", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Sword of Light", "Custom UI Rod", 0.1700, true, false, "Who is more foolish, the child afraid of the dark or the man afraid of the light? <br />[Black Market Exclusive]", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Tiki Rod", "Custom UI Rod", 0.0500, true, false, "Only obtainable during Fischfest 2; A carved island totem with a 30% chance to bless fish with Tiki style and a hefty fish size boost. A tiki mask watches the center of the catc...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Tranquility Rod", "Custom UI Rod", 0.1500, true, false, "A serene flute-shaped rod that summons a cascade of musical notes with every catch, granting a 15% chance to bestow the Spirit mutation.", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Tryhard Rod", "Custom UI Rod", -0.3700, true, false, "Every cast is a challenge. Every catch, a victory. -RoReddo [Controlled/Herculean Enchant REQUIRED]", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Verdant Oath", "Custom UI Rod", 0.1000, true, false, "Forged where ancient roots coil through sacred soil, this blade breathes with the quiet will of the wild; a living power bound by the forest's timeless oath...", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Webweaver Rod", "Custom UI Rod", 0.0300, true, false, "Only obtainable during FischFright 3;<br>A terrifying web-spun creation that lurks in the shadows, ensnaring deep-dwelling horrors in a sticky web of venomous doom.", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false),
                P("Xorcist", "Custom UI Rod", 0.0800, true, false, "Static builds as the fish thrashes and the crowd grows. When the bar fills it slashes in an X. Right click to spend static on a supercharged slash.", 0x26282E, 0x434B5B, 0x848587, 0xF1F1F1, 0xFFFFFF, 0x000000, 10, 6, 8, false)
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
