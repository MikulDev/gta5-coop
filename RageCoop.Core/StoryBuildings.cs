namespace RageCoop.Core
{
    [System.Flags]
    internal enum InteriorState : byte { Unknown = 0, Known = 1, Disabled = 2, Capped = 4 }
    internal enum SetState : byte { Unknown = 0, Off = 1, On = 2 }

    internal struct Interior
    {
        public string Type;
        public GTA.Math.Vector3 Position;
        /// <summary>Optional furniture and mess that the story switches on and off.</summary>
        public string[] Sets;
        public Interior(string type, float x, float y, float z, params string[] sets) { Type = type; Position = new GTA.Math.Vector3(x, y, z); Sets = sets; }
    }

    /// <summary>
    /// Doors and interiors whose state depends on the story progress in each player's own save. Taken from the
    /// game's building_controller script (1.0.3889.0). Sent by index, so all players need the same lists.
    /// </summary>
    internal static class StoryBuildings
    {
        /// <summary>IDs the game registers its story doors under, the same for everybody.</summary>
        public static readonly int[] Doors =
        {
            1804701345, 1403601067, -2031139496, 1796834809, 96153298, -281080954, 183249434, 758345384, -1069262641, 1968521986,
            -2143706301, -1403421822, -1950137670, 1226259807, 1090833557, 897332612, 1095946640, 801975945, -167996547, -1935818563,
            1891185217, 1236591681, 1980808685, 1352749757, -566554453, 1284749450, 261851994, 217646625, 1801139578, -2123275866,
            1312689981, -595055661, -265260897, -1284867488, 302307081, -681886015, -2086556500, -1496386696, -2097039789, -2127416656,
            -1986583853, 776026812, 698422331, 535076355, 474675599, -1978427516, -1700375831, 613961892, -272570634, -1040675994,
            1201219326, 1736361794, 1113956670, -1361617046, -1871080926, 1168079979, 1206354175, -1038180727, 1200466273, 1391004277,
            -459199009, -288764223, -252283844, -826072862, 763780711, -874851305, -1480820165, 949391213, 212192855, -126474752,
            1765671336, 792295685, 563273144, -726993043, 178228075, 1852297978, -565026078, 1646172266, 204467342, 2047070410,
            1417775309, -106474626, 1840510598, 1382825971, 232536303, 1267246609, -1900237971, 2077901353, -2102079126, -1905793212,
            -1797032505, -62235167, -1727188163, -562748873, 1976429759, 1341041543, -1631467220, -1788473129, -1831288286, 963876966,
            1773088812, -1332101528, -1811763714, 1608500665, -1456048340, 943854909, -89065356, -925491840, 1999872275, 1538555582,
            -961994186, -1772472848, -46374650, -358302761, -1237936041, 1487374207, -199126299, -897071863, -864465775, -208439480,
            -1001088805, 756894459, 476981677, 2081647379, 169965357, 311232516, -1563127729, 759145763, -84399179, -461898059,
            1259065971, -884051216, 243782214, 714115627, 1668106976, 1382347031, -966790948, -2068750132, -1716533184, 2146505927,
            1874948872, -1965020851, 1951546856, -431382051, -293975210, -785215289, -366143778, 440819155, -588495243, 1815504139,
            1344911780, -320891223, 1511747875, -1517722103, -1093199712, 1902048492, -444768985, 404057594, -1417472813, -1376084479,
            457472151, 1071759151, -2119023917, -1488490473, -511187813, -248569395, 989443413, 2022251829, 649820567, 537455378,
            1121431731, -1437380438, -946336965, 1893144650, 435841678, 948508314, -1796714665, -1155247245, 782482084, -1194470801,
            -2129698061, 1487704245, 1529812051, 904342475, -795418380, -1502457334, -1994188940, -621770121, 1018580481, 421926217,
            -1331552374, -293141277, 506750037, 1496005418, -1863079210, -2018911784, -93934272, 667682830, 1876735830, -2112857171,
            2046930518, 1208502884, 1986432421, -722798986, 204301578, -320140460, 65222916, -920027322, -58432001, -2007378629,
            418772613, 1679064921, 412198396, -1053755588, -53446139, 1333960556, -41786493, 1750120734, 1661506222, -2116116146,
            -74083138, -1670085357, -1561220679, -1056676386,
        };

        /// <summary>Closed off until the story needs them. Being inside a disabled one shows nothing at all.</summary>
        public static readonly Interior[] Interiors =
        {
            new Interior("v_comedy", -447.4833f, 280.3197f, 77.5215f),
            new Interior("v_psycheoffice", -1906.786f, -573.7576f, 19.0773f),
            new Interior("v_ranch", 1399.973f, 1148.756f, 113.3336f),
            new Interior("v_recycle", -598.6379f, -1608.399f, 26.0108f),
            new Interior("v_rockclub", -556.5089f, 286.3181f, 81.1763f),
            new Interior("v_janitor", -111.7116f, -11.912f, 69.5196f),
            new Interior("v_lesters", 1274.934f, -1714.726f, 53.7715f),
            new Interior("v_torture", 147.433f, -2201.37f, 3.688f),
            new Interior("v_cinema", 320.9934f, 265.2515f, 82.1221f),
            new Interior("v_cinema", -1425.564f, -244.3f, 15.8053f),
            new Interior("v_cinema", 377.153f, -717.567f, 10.0536f),
            new Interior("v_epsilonism", 245.1564f, 370.211f, 104.7382f),
            new Interior("v_garages", 173.1176f, -1003.279f, -99.9999f),
            new Interior("v_garagem", 199.9715f, -999.6678f, -100f),
            new Interior("hei_dlc_garage_high_new", 228.6058f, -992.0537f, -99.9999f),
            new Interior("v_sheriff", 1854.254f, 3686.739f, 33.2671f),
            new Interior("v_sheriff2", -444.8907f, 6013.587f, 30.7164f),
            new Interior("v_lab", 3522.845f, 3707.965f, 19.9918f),
            new Interior("v_sweat", 717.2994f, -974.4271f, 23.9142f),
            new Interior("v_sweatempty", 717.299f, -974.4271f, 23.9142f),
            new Interior("v_farmhouse", 2449.785f, 4983.825f, 45.8106f),
            new Interior("v_foundry", 1087.195f, -1988.445f, 28.649f),
            new Interior("v_abattoir", 982.233f, -2160.382f, 28.4761f),
            new Interior("v_chopshop", 479.0568f, -1316.825f, 28.2038f),
            new Interior("v_58_sol_office", -1005.663f, -478.3461f, 49.0265f),
            new Interior("dt1_03_carpark", -16.29585f, -684.0385f, 33.50832f),
            new Interior("v_apart_midspaz", 341.1f, -1000f, -99.2f),
            new Interior("v_garagem_sp", 199.9716f, -1018.954f, -100f),
            new Interior("v_bahama", -1388.001f, -618.4197f, 30.8196f),
        };

        /// <summary>Interiors that change their contents with the story.</summary>
        public static readonly Interior[] Furnished =
        {
            new Interior("V_Michael", -811.2679f, 179.3344f, 75.7408f, "V_Michael_M_items", "V_Michael_M_moved", "V_Michael_D_items", "V_Michael_D_Moved", "V_Michael_S_items", "V_Michael_S_items_swap", "V_Michael_L_Items", "V_Michael_L_Moved", "V_Michael_M_items_swap", "V_Michael_FameShame", "V_Michael_JewelHeist", "Michael_premier", "V_Michael_plane_ticket", "burgershot_yoga", "V_Michael_bed_tidy", "V_Michael_bed_Messy"),
            new Interior("V_Michael_Garage", -810.5301f, 187.7868f, 71.4786f, "V_Michael_Scuba"),
            new Interior("V_Sweat", 707.2563f, -965.147f, 29.4179f, "Jewel_Gasmasks", "V_53_Agency _Overalls", "V_53_Agency_Blueprint", "V_35_KitBag", "V_35_Body_Armour", "V_35_Fireman"),
            new Interior("V_Trailer", 1973.805f, 3818.555f, 32.4363f, "V_26_Trevor_Helmet1", "V_24_Trevor_Briefcase1", "V_26_Michael_Stay1"),
            new Interior("V_TrailerTRASH", 1973.805f, 3818.555f, 32.4363f, "V_26_Trevor_Helmet3", "V_24_Trevor_Briefcase3", "V_26_Michael_Stay3"),
            new Interior("V_TrailerTidy", 1973.805f, 3818.555f, 32.4363f, "V_26_Trevor_Helmet2", "V_24_Trevor_Briefcase2", "V_26_Michael_Stay2"),
            new Interior("v_carshowroom", -30.8793f, -1088.336f, 25.4221f, "shutter_open", "shutter_closed", "csr_beforeMission", "csr_afterMissionA", "csr_afterMissionB", "csr_inMission"),
            new Interior("v_hospital", 300.9423f, -586.1784f, 42.2919f, "Hospitaldoorsanim", "Hospitaldoorsfixed"),
            new Interior("v_trevors", -1157.129f, -1523.028f, 9.6327f, "swap_clean_apt", "layer_mess_A", "layer_mess_B", "layer_mess_C", "layer_sextoys_a", "layer_wade_shit", "swap_wade_sofa_A", "layer_debra_pic", "layer_torture", "swap_sofa_A", "swap_sofa_B", "layer_whiskey", "swap_mrJam_A", "swap_mrJam_B", "swap_mrJam_C"),
            new Interior("v_franklins", -13.9623f, -1440.614f, 30.1015f, "V_57_FranklinStuff", "V_57_Franklin_LEFT", "V_57_GangBandana", "V_57_Safari"),
            new Interior("v_strip3", 96.4811f, -1291.294f, 28.2688f, "V_19_Trevor_Mess"),
            new Interior("v_franklinshouse", 7.0256f, 537.3075f, 175.0281f, "showhome_only", "franklin_unpacking", "franklin_settled", "progress_tshirt", "bong_and_wine", "progress_flyer", "progress_tux", "locked", "unlocked"),
        };
    }
}
