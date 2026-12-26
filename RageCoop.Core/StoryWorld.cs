using GTA.Math;

namespace RageCoop.Core
{
    /// <summary>How far something that breaks during a mission has come.</summary>
    internal enum BreakStage : byte { Unknown = 0, Whole = 1, Ready = 2, Breaking = 3, Paused = 4, Broken = 5 }

    internal struct Breakable
    {
        public string Name;
        public Vector3 Position;
        public float Radius;
        public Breakable(string name, float x, float y, float z, float radius) { Name = name; Position = new Vector3(x, y, z); Radius = radius; }
    }

    /// <summary>
    /// The parts of the world that story missions change. Sent by index, so all players need the same lists.
    /// </summary>
    internal static class StoryWorld
    {
        /// <summary>Pieces of the map that get swapped, e.g. a house and its burnt version.</summary>
        public static readonly string[] MapPieces =
        {
            "TRV1_Trail_start", "TRV1_Trail_end", "TRV1_Trail_Finish", "CS3_05_water_grp1", "CS3_05_water_grp2",
            "gasstation_ipl_group1", "gasstation_ipl_group2", "DES_Smash2_startimap", "DES_Smash2_endimap",
            "DES_StiltHouse_imapstart", "DES_StiltHouse_imapend", "des_stilthouse_rebuild",
            "bnkheist_apt_norm", "bnkheist_apt_dest", "bnkheist_apt_dest_vfx", "crashed_cargoplane",
            "prop_jb700_covered", "prop_entityXF_covered", "prop_cheetah_covered", "prop_ztype_covered",
            "cargoship", "sunkcargoship", "SUNK_SHIP_FIRE", "ship_occ_grp1", "ship_occ_grp2", "smboat", "gasparticle_grp2",
            "CS1_02_cf_offmission", "CS1_02_cf_onmission1", "CS1_02_cf_onmission2", "CS1_02_cf_onmission3", "CS1_02_cf_onmission4",
            "jetstealtunnel", "Jetsteal_ipl_grp1", "Jetsteal_ipl_grp2",
            "BH1_47_JoshHse_UnBurnt", "BH1_47_JoshHse_Burnt", "bh1_47_joshhse_firevfx", "SC1_30_Keep_Closed",
            "DT1_05_REQUEST", "FBI_colPLUG", "FBI_repair", "FIB_heist_lights", "FIB_heist_dmg", "DT1_05_rubble",
            "FIBlobbyfake", "FIBlobby", "DT1_05_HC_REMOVE", "DT1_05_HC_REQ", "DT1_05_WOFFM", "DT1_05_FIB2_Mission",
            "trailerparkA_grp1", "trailerparkA_grp2", "occl_trailerA_grp1", "trailerparkB_grp1", "trailerparkB_grp2", "occl_trailerB_grp1",
            "trailerparkC_grp1", "trailerparkC_grp2", "occl_trailerC_grp1", "trailerparkD_grp1", "trailerparkD_grp2", "occl_trailerD_grp1",
            "trailerparkE_grp1", "trailerparkE_grp2", "occl_trailerE_grp1", "methtrailer_grp1", "methtrailer_grp2", "methtrailer_grp3", "occl_meth_grp1",
            "des_farmhs_startimap", "des_farmhs_endimap", "des_farmhs_start_occl", "des_farmhs_end_occl",
            "farm", "farm_burnt", "farm_props", "farm_burnt_props", "des_farmhouse", "farmint_cap", "farmint",
            "tankerexp_grp0", "tankerexp_grp1", "tankerexp_grp2", "tankerexp_grp3", "DES_tankerexp", "DES_tankercrash", "tankercrash_grp1", "tankercrash_grp2",
            "dockcrane1", "CanyonRvrShallow", "CanyonRvrDeep", "ch1_02_closed", "ch1_02_open",
            "railing_start", "railing_end", "canyonriver01", "canyonriver01_traincrash", "coronertrash", "Coroner_Int_off", "Coroner_Int_on",
            "id2_14_pre_no_int", "id2_14_during1", "id2_14_during2", "id2_14_on_fire", "id2_14_post_no_int", "id2_14_during_door", "burnt_switch_off",
            "RC12B_Default", "RC12B_Destroyed", "RC12B_Fixed", "RC12B_HospitalInterior",
            "TrevorsTrailer", "TrevorsTrailerTrash", "TrevorsTrailerTidy", "scafstartimap", "scafendimap", "chop_props", "DT1_21_prop_lift_on", "DT1_21_ConSiteAssass",
            "jewel2fake", "post_hiest_unload", "bh1_16_refurb", "bh1_16_doors_shut", "refit_unload", "v_tunnel_hole_swap", "v_tunnel_hole",
            "cs5_4_trains", "ld_rail_01_track", "ld_rail_02_track", "carshowroom_broken", "carshowroom_boarded", "shr_int", "fakeint", "DT1_03_Shutter",
            "vb_30_emissive", "vb_30_murder", "vb_30_crimetape", "sheriff_cap", "CS1_16_Sheriff_Cap", "KorizTempWalls", "mic3_chopper_debris",
            "chemgrill_grp1", "Plane_crash_trench", "DT1_03_Gr_Closed", "FINBANK", "PAPER1_RCM_ALT", "PAPER1_RCM", "SP1_10_fake_interior", "SP1_10_real_interior",
            "facelobbyfake", "facelobby", "atriumglstatic", "atriumglmission", "atriumglcut", "chophillskennel",
            "prologue01", "prologue01c", "prologue01d", "prologue01e", "prologue01f", "prologue01g", "prologue01h", "prologue01i", "prologue01j", "prologue01k", "prologue01z",
            "prologue02", "prologue03", "prologue03b", "prologue03_grv_dug", "prologue03_grv_cov", "prologue03_grv_fun", "prologue_grv_torch",
            "prologue04", "prologue04b", "prologue04_cover", "prologue05", "prologue05b", "prologue06", "prologue06b", "prologue06_int", "prologue06_pannel",
            "prologue_m2_door", "prologue_occl", "prologuerd", "prologuerdb", "prologue_DistantLights", "prologue_LODLights", "DES_ProTree_start", "DES_ProTree_start_lod",
        };

        /// <summary>Things that collapse or burst with an animation. At most 32.</summary>
        public static readonly Breakable[] Breakables =
        {
            new Breakable("DES_StiltHouse", -1020.5f, 663.41f, 154.75f, 50),
            new Breakable("des_frenchdoor", -817.1669f, 178.0146f, 75.7095f, 3),
            new Breakable("des_tvsmash", -809.962f, 170.919f, 75.7407f, 3),
            new Breakable("DES_Scaffolding", -1093.4f, -1653.1f, 3, 10),
            new Breakable("DES_Showroom", -56.13f, -1097.6f, 25.16f, 10),
            new Breakable("DES_FarmHs", 2457.15f, 4968.79f, 48.677f, 45),
            new Breakable("DES_methtrailer", 36.9364f, 3730.9f, 38.6028f, 10),
            new Breakable("des_shipsink", -159.7051f, -2374.318f, 5.0459f, 50),
            new Breakable("DES_traincrash", -532.3054f, 4551.624f, 95.64178f, 5),
            new Breakable("DES_Smash2", 890.3647f, -2367.289f, 28.10582f, 10),
            new Breakable("DES_hospitaldoors", 299.4302f, -584.8925f, 42.2629f, 100),
            new Breakable("DES_gasstation01", -85.55f, 6416.99f, 29.37f, 10),
            new Breakable("DES_tankercrash", 1725.755f, -1636.373f, 117.9358f, 20),
            new Breakable("des_tankerexplosion", 1725.755f, -1636.373f, 117.9358f, 20),
            new Breakable("DES_FIB_Door", 126.5f, -742.9f, 250.5f, 10),
            new Breakable("des_server", 126, -756, 250, 10),
            new Breakable("DES_FIBstair", 128.5895f, -728.891f, 253.1521f, 100),
            new Breakable("DES_FIB_Ceil", 131.169f, -743.808f, 253.141f, 10),
            new Breakable("DES_FIB_Floor", 152.2996f, -736.47f, 253.0175f, 10),
            new Breakable("des_finale_tunnel", 7.25f, -656.98f, 17.14f, 50),
            new Breakable("des_finale_vault", 7.25f, -656.98f, 17.14f, 50),
            new Breakable("DES_VaultDoor001", 5298.889f, -5189.087f, 82.5182f, 10),
            new Breakable("des_prologue_door", 5318.2f, -5185.1f, 83.7f, 10),
        };

        // The game's own numbers for these states
        public const int Reset = 2, Prepare = 4, Prepared = 5, Start = 6, Playing = 7, End = 9, Ended = 10, Pause = 12, Resume = 13;

        public static BreakStage StageOf(int state)
        {
            switch (state)
            {
                case 1: case Reset: case 3: case 11: return BreakStage.Whole;
                case Prepare: case Prepared: return BreakStage.Ready;
                case Start: case Playing: case 8: case Resume: return BreakStage.Breaking;
                case Pause: return BreakStage.Paused;
                case End: case Ended: return BreakStage.Broken;
                default: return BreakStage.Unknown;
            }
        }

        /// <summary>
        /// The next state to set here to follow the leader, or 0 for nothing (yet). It has to be prepared
        /// before it can start, so following takes several calls.
        /// </summary>
        /// <param name="touched">We changed it before, so we may also put it back</param>
        public static int Follow(BreakStage leader, int mine, bool touched)
        {
            var stage = StageOf(mine);
            if (stage == BreakStage.Unknown) { return 0; }
            switch (leader)
            {
                case BreakStage.Whole:
                    return touched && (stage == BreakStage.Broken || stage == BreakStage.Paused) ? Reset : 0;
                case BreakStage.Ready:
                    return stage == BreakStage.Whole ? Prepare : touched && stage == BreakStage.Broken ? Reset : 0;
                case BreakStage.Breaking:
                    return stage == BreakStage.Whole ? Prepare : mine == Prepared ? Start : stage == BreakStage.Paused ? Resume : 0;
                case BreakStage.Paused:
                    return stage == BreakStage.Whole ? Prepare : mine == Prepared ? Start : mine == Playing ? Pause : 0;
                case BreakStage.Broken:
                    return stage == BreakStage.Whole || mine == Prepared ? End : stage == BreakStage.Paused ? Resume : 0;
                default:
                    return 0;
            }
        }

        public static byte[] Pack(bool[] active)
        {
            var bytes = new byte[(active.Length + 7) / 8];
            for (int i = 0; i < active.Length; i++) { if (active[i]) { bytes[i / 8] |= (byte)(1 << (i % 8)); } }
            return bytes;
        }
        public static bool IsActive(byte[] packed, int i) => i / 8 < packed.Length && (packed[i / 8] & (1 << (i % 8))) != 0;
    }
}
