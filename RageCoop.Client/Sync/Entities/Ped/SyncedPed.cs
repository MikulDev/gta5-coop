using GTA;
using GTA.Math;
using GTA.Native;
using LemonUI.Elements;
using RageCoop.Core;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace RageCoop.Client
{
    /// <summary>
    /// ?
    /// </summary>
    public partial class SyncedPed : SyncedEntity
    {

        /// <summary>
        /// Create a local entity (outgoing sync)
        /// </summary>
        /// <param name="p"></param>
        internal SyncedPed(Ped p)
        {
            ID = EntityPool.RequestNewID();
            p.CanWrithe = false;
            MainPed = p;
            OwnerID = Main.LocalPlayerID;
            Scripted = p.PopulationType == EntityPopulationType.Mission;
            // Missions protect their characters from accidents this way
            if (!Scripted) { p.IsOnlyDamagedByPlayer = false; }
            FirstPosition = p.Position;
            SendFullNextFrame = true;

            //Function.Call(Hash.SET_PED_IS_IGNORED_BY_AUTO_OPEN_DOORS, false);
            MainPed.SetConfigFlag(PedConfigFlagToggles.DisableHurt, true);
            // MainPed.SetConfigFlag((int)PedConfigFlags.CPED_CONFIG_FLAG_DisableMelee, true);

        }

        /// <summary>
        /// Create an empty character with ID
        /// </summary>
        internal SyncedPed(int id)
        {
            ID = id;
            LastSynced = Main.Ticked;
        }

        internal override void Update()
        {
            if (Owner == null) { OwnerID = OwnerID; return; }
            if (IsPlayer)
            {
                RenderNameTag();
            }

            // Check if all data avalible
            if (!IsReady) { return; }

            // Appearance unknown until the first full update
            if (LastFullSynced == 0) { return; }

            // Skip update if no new sync message has arrived.
            if (!NeedUpdate) { return; }

            if (MainPed == null || !MainPed.Exists())
            {
                if (!CreateCharacter())
                {
                    ReportMissing();
                    return;
                }
                _missingSince = null;
            }

            // Need to update state
            if (LastFullSynced >= LastUpdated)
            {
                if (MainPed != null && (Model != MainPed.Model.Hash))
                {
                    if (!CreateCharacter())
                    {
                        return;
                    }
                }

                if (!Main.Settings.ShowPlayerBlip && (byte)BlipColor != 255) BlipColor = (BlipColor)255;
                // 255 means "no blip". Players should still get one while "Show player blip" is on,
                // so fall back to the default player colour when none has arrived.
                if (IsPlayer && Main.Settings.ShowPlayerBlip && (byte)BlipColor == 255) BlipColor = GTA.BlipColor.White;
                if ((byte)BlipColor == 255 && PedBlip != null)
                {
                    PedBlip.Delete();
                    PedBlip = null;
                }
                else if ((byte)BlipColor != 255 && PedBlip == null)
                {
                    PedBlip = MainPed.AddBlip();


                    PedBlip.Color = BlipColor;
                    PedBlip.Sprite = BlipSprite;
                    PedBlip.Scale = BlipScale;
                }
                if (PedBlip != null)
                {
                    if (PedBlip.Color != BlipColor)
                    {
                        PedBlip.Color = BlipColor;
                    }
                    if (PedBlip.Sprite != BlipSprite)
                    {
                        PedBlip.Sprite = BlipSprite;
                    }
                    if (IsPlayer)
                    {
                        PedBlip.Name = Owner.Username;
                    }
                }

                // Merged characters come without a record of their clothes
                if (_lastClothes == null || !Clothes.SequenceEqual(_lastClothes))
                {
                    SetClothes();
                }

                CheckCurrentWeapon();

                var visible = IsPlayer || !IsHidden;
                if (MainPed.IsVisible != visible && !Game.IsCutsceneActive) { MainPed.IsVisible = visible; }
                if (visible) { Attachments.EnsureRoom(MainPed); }
                ShowSide();
            }

            if (MainPed.IsDead)
            {
                if (Health > 0)
                {
                    if (IsPlayer)
                    {
                        MainPed.Resurrect();
                    }
                    else if (!StoryRules.CountsAsKill(IsAlly, KilledByUs()))
                    {
                        // An accident that only happened here
                        CrashTrail.Note($"Ped {ID} died here only, revived");
                        MainPed.Resurrect();
                        ConfigurePuppet(Adopted);
                    }
                    else
                    {
                        // Sent reliably, so give the owner time to answer
                        if (Environment.TickCount - _lastKillSent > 1000)
                        {
                            _lastKillSent = Environment.TickCount;
                            SyncEvents.TriggerPedKilled(this);
                        }
                    }
                }
            }
            else if (IsPlayer && (MainPed.Health != Health))
            {
                MainPed.Health = Health;

                if (Health <= 0 && !MainPed.IsDead)
                {
                    MainPed.IsInvincible = false;
                    MainPed.Kill();
                    return;
                }
            }

            if (!IsPlayer && Health <= 0 && !MainPed.IsDead)
            {
                LetGo(MainPed);
                MainPed.IsInvincible = false;
                _shownAlly = null;
                MainPed.Kill();
                return;
            }

            if (Speed >= 4)
            {
                DisplayInVehicle();
            }
            else
            {
                if (MainPed.IsInVehicle()) { MainPed.Task.LeaveVehicle(LeaveVehicleFlags.WarpOut); return; }
                var parent = IsAttached && !IsRagdoll && !MainPed.IsDead ? Attachments.FindParent(Attachment.ParentID) : null;
                if (parent != null && parent != MainPed && !parent.IsAttachedTo(MainPed))
                {
                    DisplayHeld(parent, Attachment.Offset, SyncRules.ToGameAngles(Attachment.Rotation), IsSharingSeat);
                }
                else
                {
                    StopHolding();
                    DisplayOnFoot();
                }
            }

            if (IsSpeaking)
            {
                if (Main.Ticked - LastSpeakingTime < 10)
                {
                    DisplaySpeaking(true);
                }
                else
                {
                    DisplaySpeaking(false);

                    IsSpeaking = false;
                    LastSpeakingTime = 0;
                }
            }

            LastUpdated = Main.Ticked;
        }

        private void RenderNameTag()
        {
            if (!Owner.DisplayNameTag || !Main.Settings.ShowPlayerNameTag || MainPed == null || !MainPed.IsVisible || !MainPed.IsInRange(Main.PlayerPosition, 40f))
            {
                return;
            }

            Vector3 targetPos = MainPed.Bones[Bone.IKHead].Position;
            Point toDraw = default;
            if (Util.WorldToScreen(targetPos, ref toDraw))
            {
                toDraw.Y -= 100;
                new ScaledText(toDraw, Owner.Username, 0.4f, GTA.UI.Font.ChaletLondon)
                {
                    Outline = true,
                    Alignment = GTA.UI.Alignment.Center,
                    Color = Owner.HasDirectConnection ? Color.FromArgb(179, 229, 252) : Color.White,
                }.Draw();
            }
        }

        /// <summary>For finding out why somebody is invisible on one screen only.</summary>
        private void ReportMissing()
        {
            if (_missingSince == null) { _missingSince = Environment.TickCount; }
            if (_toldMissing || Environment.TickCount - _missingSince.Value < 5000) { return; }
            _toldMissing = true;
            Main.Logger.Warning($"Ped {ID} of {Owner?.Username} can't be shown: model 0x{Model.Hash:X8}, exists: {Model.IsInCdImage}, loaded: {Model.IsLoaded}, "
                + $"scripted: {Scripted}, waiting for twin: {WaitingSince != null}, peds here: {EntityPool.allPeds.Length}, distance: {Position.DistanceTo(Main.PlayerPosition):0}");
        }

        private bool CreateCharacter()
        {
            if (!Adopted)
            {
                switch (EntityMerger.Resolve(this))
                {
                    case EntityMerger.Result.Adopted: SetClothes(); return true;
                    case EntityMerger.Result.Wait: return false;
                }
            }
            Adopted = false;
            HurtsFriends = null;
            if (MainPed != null)
            {
                if (MainPed.Exists())
                {
                    // Main.Logger.Debug($"Removing ped {ID}. Reason:CreateCharacter");
                    MainPed.Kill();
                    MainPed.MarkAsNoLongerNeeded();
                    MainPed.Delete();
                }

                MainPed = null;
            }

            if (PedBlip != null)
            {
                PedBlip.Delete();
                PedBlip = null;
            }
            if (!Model.IsLoaded)
            {
                Model.Request();
                return false;
            }

            if ((MainPed = Util.CreatePed(Model, Position)) == null)
            {
                return false;
            }

            Model.MarkAsNoLongerNeeded();

            ConfigurePuppet();
            SetClothes();

            if (IsPlayer) { MainPed.IsInvincible = true; }
            if (IsInvincible) { MainPed.IsInvincible = true; }

            lock (EntityPool.PedsLock)
            {
                // Add to EntityPool so this Character can be accessed by handle.
                EntityPool.Add(this);
            }

            return true;
        }

        /// <summary>Whether we are the reason why our copy of somebody else's character died.</summary>
        private bool KilledByUs()
        {
            var killer = MainPed.Killer;
            if (killer == null) { return MainPed.HasBeenDamagedBy(Main.P); }
            return killer == Main.P || killer == Main.P.CurrentVehicle || (killer == Main.P.LastVehicle && ((Vehicle)killer).Driver == null);
        }

        /// <summary>Allies are only ever harmed in their owner's game. Here they'd die from things that didn't happen there.</summary>
        private void ShowSide()
        {
            if (IsPlayer || _shownAlly == IsAlly) { return; }
            _shownAlly = IsAlly;
            MainPed.IsInvincible = IsAlly || IsInvincible;
            MainPed.CanBeDraggedOutOfVehicle = !IsAlly;
        }

        /// <summary>
        /// Stop the ped from acting on its own; the owner's updates move it from now on.
        /// </summary>
        internal void ConfigurePuppet(bool keepRelationship = false)
        {
            MainPed.BlockPermanentEvents = true;
            MainPed.CanWrithe = false;
            MainPed.CanBeDraggedOutOfVehicle = true;
            // What others do to an NPC, its owner reports. Players are invincible here anyway.
            MainPed.IsOnlyDamagedByPlayer = !IsPlayer;
            _shownAlly = null;
            if (IsPlayer)
            {
                // Same group as us, so whoever attacks us (mission enemies, gangs) attacks them too
                MainPed.RelationshipGroup = Game.Player.Character.RelationshipGroup;
            }
            else if (!keepRelationship)
            {
                MainPed.RelationshipGroup = Main.SyncedPedsGroup;
            }
            MainPed.IsFireProof = false;
            MainPed.IsExplosionProof = false;

            Function.Call(Hash.SET_PED_DROPS_WEAPONS_WHEN_DEAD, MainPed.Handle, false);
            Function.Call(Hash.SET_PED_CAN_BE_TARGETTED, MainPed.Handle, true);
            Function.Call(Hash.SET_PED_CAN_BE_TARGETTED_BY_PLAYER, MainPed.Handle, Game.Player, true);
            Function.Call(Hash.SET_PED_GET_OUT_UPSIDE_DOWN_VEHICLE, MainPed.Handle, false);
            Function.Call(Hash.SET_CAN_ATTACK_FRIENDLY, MainPed.Handle, true, true);
            Function.Call(Hash.SET_PED_IS_IGNORED_BY_AUTO_OPEN_DOORS, MainPed.Handle, false);
            Function.Call(Hash.SET_PED_CAN_EVASIVE_DIVE, MainPed.Handle, false);

            MainPed.SetConfigFlag(PedConfigFlagToggles.DrownsInWater, false);
            MainPed.SetConfigFlag(PedConfigFlagToggles.DisableHurt, true);
            MainPed.SetConfigFlag(PedConfigFlagToggles.DisableExplosionReactions, true);
            MainPed.SetConfigFlag(PedConfigFlagToggles.AvoidTearGas, false);
            MainPed.SetConfigFlag(PedConfigFlagToggles.IgnoreBeingOnFire, true);
            MainPed.SetConfigFlag(PedConfigFlagToggles.DisableEvasiveDives, true);
            MainPed.SetConfigFlag(PedConfigFlagToggles.DisablePanicInVehicle, true);
            MainPed.SetConfigFlag(PedConfigFlagToggles.BlockNonTemporaryEvents, true);
            MainPed.SetConfigFlag(PedConfigFlagToggles.DisableShockingEvents, true);
        }

        /// <summary>
        /// Let the ped think for itself again after we became its owner.
        /// </summary>
        internal void ReleasePuppet()
        {
            StopHolding();
            MainPed.IsOnlyDamagedByPlayer = IsAlly;
            MainPed.CanBeDraggedOutOfVehicle = true;
            if (_shownAlly == true) { MainPed.IsInvincible = IsInvincible; }
            _shownAlly = null;
            MainPed.BlockPermanentEvents = false;
            Function.Call(Hash.SET_PED_GET_OUT_UPSIDE_DOWN_VEHICLE, MainPed.Handle, true);
            Function.Call(Hash.SET_PED_CAN_EVASIVE_DIVE, MainPed.Handle, true);
            MainPed.SetConfigFlag(PedConfigFlagToggles.IgnoreBeingOnFire, false);
            MainPed.SetConfigFlag(PedConfigFlagToggles.DisableExplosionReactions, false);
            MainPed.SetConfigFlag(PedConfigFlagToggles.DisableEvasiveDives, false);
            MainPed.SetConfigFlag(PedConfigFlagToggles.DisablePanicInVehicle, false);
            MainPed.SetConfigFlag(PedConfigFlagToggles.BlockNonTemporaryEvents, false);
            MainPed.SetConfigFlag(PedConfigFlagToggles.DisableShockingEvents, false);

            // Scripts give their own peds orders; passers-by need something to do
            if (Scripted || MainPed.IsDead) { return; }
            MainPed.RelationshipGroup = Function.Call<int>(Hash.GET_HASH_KEY, MainPed.Gender == Gender.Male ? "CIVMALE" : "CIVFEMALE");
            var veh = MainPed.CurrentVehicle;
            if (veh == null) { MainPed.Task.WanderAround(); }
            else if (veh.Driver == MainPed) { MainPed.Task.CruiseWithVehicle(veh, 15f, DrivingStyle.Normal); }
        }

        private void SetClothes()
        {
            for (byte i = 0; i < 12; i++)
            {
                Function.Call(Hash.SET_PED_COMPONENT_VARIATION, MainPed.Handle, i, (int)Clothes[i], (int)Clothes[i + 12], (int)Clothes[i + 24]);
            }
            _lastClothes = Clothes;
        }


        private void DisplayOnFoot()
        {

            if (IsInParachuteFreeFall)
            {
                MainPed.PositionNoOffset = Vector3.Lerp(MainPed.ReadPosition(), Position + Velocity, 0.5f);
                MainPed.Quaternion = Rotation.ToQuaternion();

                if (!Function.Call<bool>(Hash.IS_ENTITY_PLAYING_ANIM, MainPed.Handle, "skydive@base", "free_idle", 3))
                {
                    Function.Call(Hash.TASK_PLAY_ANIM, MainPed.Handle, LoadAnim("skydive@base"), "free_idle", 8f, 10f, -1, 0, -8f, 1, 1, 1);
                }
                return;
            }

            if (IsParachuteOpen)
            {
                if (ParachuteProp == null)
                {
                    Model model = 1740193300;
                    model.Request(1000);
                    if (model != null)
                    {
                        ParachuteProp = World.CreateProp(model, MainPed.ReadPosition(), MainPed.ReadRotation(), false, false);
                        model.MarkAsNoLongerNeeded();
                        ParachuteProp.IsPositionFrozen = true;
                        ParachuteProp.IsCollisionEnabled = false;

                        ParachuteProp.AttachTo(MainPed.Bones[Bone.SkelSpine2], new Vector3(3.6f, 0f, 0f), new Vector3(0f, 90f, 0f));
                    }
                    MainPed.Task.ClearAllImmediately();
                    MainPed.Task.ClearSecondary();
                }

                MainPed.PositionNoOffset = Vector3.Lerp(MainPed.ReadPosition(), Position + Velocity, 0.5f);
                MainPed.Quaternion = Rotation.ToQuaternion();

                if (!Function.Call<bool>(Hash.IS_ENTITY_PLAYING_ANIM, MainPed.Handle, "skydive@parachute@first_person", "chute_idle_right", 3))
                {
                    Function.Call(Hash.TASK_PLAY_ANIM, MainPed, LoadAnim("skydive@parachute@first_person"), "chute_idle_right", 8f, 10f, -1, 0, -8f, 1, 1, 1);
                }

                return;
            }
            if (ParachuteProp != null)
            {
                if (ParachuteProp.Exists())
                {
                    ParachuteProp.Delete();
                }
                ParachuteProp = null;
            }

            if (IsOnLadder)
            {
                if (Velocity.Z < 0)
                {
                    string anim = Velocity.Z < -2f ? "slide_climb_down" : "climb_down";
                    if (_currentAnimation[1] != anim)
                    {
                        MainPed.Task.ClearAllImmediately();
                        _currentAnimation[1] = anim;
                    }

                    if (!Function.Call<bool>(Hash.IS_ENTITY_PLAYING_ANIM, MainPed.Handle, "laddersbase", anim, 3))
                    {
                        MainPed.Task.PlayAnimation("laddersbase", anim, 8f, -1, AnimationFlags.Loop);
                    }
                }
                else
                {
                    if (Math.Abs(Velocity.Z) < 0.5)
                    {
                        if (_currentAnimation[1] != "base_left_hand_up")
                        {
                            MainPed.Task.ClearAllImmediately();
                            _currentAnimation[1] = "base_left_hand_up";
                        }

                        if (!Function.Call<bool>(Hash.IS_ENTITY_PLAYING_ANIM, MainPed.Handle, "laddersbase", "base_left_hand_up", 3))
                        {
                            MainPed.Task.PlayAnimation("laddersbase", "base_left_hand_up", 8f, -1, AnimationFlags.Loop);
                        }
                    }
                    else
                    {
                        if (_currentAnimation[1] != "climb_up")
                        {
                            MainPed.Task.ClearAllImmediately();
                            _currentAnimation[1] = "climb_up";
                        }

                        if (!Function.Call<bool>(Hash.IS_ENTITY_PLAYING_ANIM, MainPed.Handle, "laddersbase", "climb_up", 3))
                        {
                            MainPed.Task.PlayAnimation("laddersbase", "climb_up", 8f, -1, AnimationFlags.Loop);
                        }
                    }
                }

                SmoothTransition();
                return;
            }
            else if (MainPed.IsTaskActive(TaskType.CTaskGoToAndClimbLadder))
            {
                MainPed.Task.ClearAllImmediately();
                _currentAnimation[1] = "";
            }

            if (IsVaulting)
            {
                if (!MainPed.IsVaulting)
                {
                    MainPed.Task.Climb();
                }

                SmoothTransition();

                return;
            }
            if (!IsVaulting && MainPed.IsVaulting)
            {
                MainPed.Task.ClearAllImmediately();
            }

            if (IsOnFire && !MainPed.IsOnFire)
            {
                Function.Call(Hash.START_ENTITY_FIRE, MainPed);
            }
            else if (!IsOnFire && MainPed.IsOnFire)
            {
                Function.Call(Hash.STOP_ENTITY_FIRE, MainPed);
            }

            if (IsJumping)
            {
                if (!_lastIsJumping)
                {
                    _lastIsJumping = true;
                    MainPed.Task.Jump();
                }

                SmoothTransition();
                return;
            }
            _lastIsJumping = false;

            if (IsRagdoll || (IsPlayer && Health == 0))
            {
                if (!MainPed.IsRagdoll)
                {
                    MainPed.Ragdoll();
                }
                SmoothTransition();
                if (!_lastRagdoll)
                {
                    _lastRagdoll = true;
                    _lastRagdollTime = Main.Ticked;
                }
                return;
            }
            if (MainPed.IsRagdoll)
            {
                if (Speed == 0)
                {
                    MainPed.CancelRagdoll();
                }
                else
                {
                    MainPed.Task.ClearAllImmediately();
                }
                _lastRagdoll = false;
                return;
            }

            if (IsReloading)
            {
                if (!MainPed.IsTaskActive(TaskType.CTaskReloadGun))
                {
                    MainPed.Task.ReloadWeapon();
                }
                /*
                if (!_isPlayingAnimation)
                {
                    string[] reloadingAnim = MainPed.GetReloadingAnimation();
                    if (reloadingAnim != null)
                    {
                        _isPlayingAnimation = true;
                        _currentAnimation = reloadingAnim;
                        MainPed.Task.PlayAnimation(_currentAnimation[0], _currentAnimation[1], 8f, -1, AnimationFlags.AllowRotation | AnimationFlags.UpperBodyOnly);
                    }
                }
                */
                SmoothTransition();
            }
            else if (IsInCover)
            {
                if (!_lastInCover)
                {
                    Function.Call(Hash.TASK_STAY_IN_COVER, MainPed.Handle);
                }

                _lastInCover = true;
                if (IsAiming)
                {
                    DisplayAiming();
                    _lastInCover = false;
                }
                else if (MainPed.IsInCover)
                {
                    SmoothTransition();
                }
            }
            else if (_lastInCover)
            {
                MainPed.Task.ClearAllImmediately();
                _lastInCover = false;
            }
            else if (IsAiming)
            {
                DisplayAiming();
            }
            else if (MainPed.IsShooting)
            {
                MainPed.Task.ClearAllImmediately();
            }
            else
            {
                WalkTo();
            }
        }

        private void CheckCurrentWeapon()
        {
            if (MainPed.Weapons.Current.Hash != (WeaponHash)CurrentWeaponHash || !WeaponComponents.Compare(_lastWeaponComponents) || (Speed <= 3 && _weaponObj?.IsVisible != true))
            {
                var asset = new WeaponAsset(CurrentWeaponHash);
                if (CurrentWeaponHash != (uint)WeaponHash.Unarmed && asset.IsValid && !asset.IsLoaded)
                {
                    asset.Request();
                    return; // Next time
                }

                MainPed.Weapons.RemoveAll();
                _weaponObj = Entity.FromHandle(Function.Call<int>(Hash.CREATE_WEAPON_OBJECT, CurrentWeaponHash, -1, Position.X, Position.Y, Position.Z, true, 0, 0));
                if (_weaponObj == null) { return; }
                if (CurrentWeaponHash != (uint)WeaponHash.Unarmed)
                {
                    if (WeaponComponents != null && WeaponComponents.Count != 0)
                    {
                        foreach (KeyValuePair<uint, bool> comp in WeaponComponents)
                        {
                            if (comp.Value)
                            {
                                Function.Call(Hash.GIVE_WEAPON_COMPONENT_TO_WEAPON_OBJECT, _weaponObj, comp.Key);
                            }
                        }
                    }
                    Function.Call(Hash.GIVE_WEAPON_OBJECT_TO_PED, _weaponObj, MainPed.Handle);
                }//HYDRAXONN EDIT: Maybe fix unarmed never working?
                else
                { //player has switched to unarmed
                    Function.Call(Hash.SET_CURRENT_PED_WEAPON, MainPed.Handle, WeaponHash.Unarmed, true);
                }
                _lastWeaponComponents = WeaponComponents;
            }
            if (Function.Call<int>(Hash.GET_PED_WEAPON_TINT_INDEX, MainPed, CurrentWeaponHash) != WeaponTint)
            {
                Function.Call<int>(Hash.SET_PED_WEAPON_TINT_INDEX, MainPed, CurrentWeaponHash, WeaponTint);
            }
        }

        private void DisplayAiming()
        {
            if (Velocity == default)
            {
                MainPed.Task.AimGunAtPosition(AimCoords, 1000);
            }
            else
            {
                Function.Call(Hash.TASK_GO_TO_COORD_WHILE_AIMING_AT_COORD, MainPed.Handle,
                Position.X + Velocity.X, Position.Y + Velocity.Y, Position.Z + Velocity.Z,
                AimCoords.X, AimCoords.Y, AimCoords.Z, 3f, false, 0x3F000000, 0x40800000, false, 512, false, 0);

            }
            SmoothTransition();
        }

        private void WalkTo()
        {
            MainPed.Task.ClearAll();
            Function.Call(Hash.SET_PED_STEALTH_MOVEMENT, MainPed, IsInStealthMode, 0);
            Vector3 predictPosition = Predict(Position) + Velocity;
            float range = predictPosition.DistanceToSquared(MainPed.ReadPosition());

            switch (Speed)
            {
                case 1:
                    if (!MainPed.IsWalking || range > 0.25f)
                    {
                        float nrange = range * 2;
                        if (nrange > 1.0f)
                        {
                            nrange = 1.0f;
                        }

                        MainPed.Task.GoStraightTo(predictPosition);
                        Function.Call(Hash.SET_PED_DESIRED_MOVE_BLEND_RATIO, MainPed.Handle, nrange);
                    }
                    LastMoving = true;
                    break;
                case 2:
                    if (!MainPed.IsRunning || range > 0.50f)
                    {
                        MainPed.Task.RunTo(predictPosition, true);
                        Function.Call(Hash.SET_PED_DESIRED_MOVE_BLEND_RATIO, MainPed.Handle, 1.0f);
                    }
                    LastMoving = true;
                    break;
                case 3:
                    if (!MainPed.IsSprinting || range > 0.75f)
                    {
                        Function.Call(Hash.TASK_GO_STRAIGHT_TO_COORD, MainPed.Handle, predictPosition.X, predictPosition.Y, predictPosition.Z, 3.0f, -1, 0.0f, 0.0f);
                        Function.Call(Hash.SET_RUN_SPRINT_MULTIPLIER_FOR_PLAYER, MainPed.Handle, 1.49f);
                        Function.Call(Hash.SET_PED_DESIRED_MOVE_BLEND_RATIO, MainPed.Handle, 1.0f);
                    }
                    LastMoving = true;
                    break;
                default:
                    if (LastMoving)
                    {
                        MainPed.Task.StandStill(2000);
                        LastMoving = false;
                    }

                    if (MainPed.IsTaskActive(TaskType.CTaskDiveToGround)) MainPed.Task.ClearAll();
                    break;
            }
            SmoothTransition();
        }

        private void SmoothTransition()
        {
            var localRagdoll = MainPed.IsRagdoll;
            var predicted = Predict(Position);
            var dist = predicted.DistanceTo(MainPed.ReadPosition());
            if (IsOff(dist))
            {
                MainPed.PositionNoOffset = predicted;
                return;
            }
            if (!(localRagdoll || MainPed.IsDead))
            {
                if (!IsAiming && !MainPed.IsGettingUp)
                {
                    var cur = MainPed.Heading;
                    var diff = Heading - cur;
                    if (diff > 180) { diff -= 360; }
                    else if (diff < -180) { diff += 360; }

                    MainPed.Heading = cur + diff / 2;
                }
                MainPed.Velocity = Velocity + 5 * dist * (predicted - MainPed.ReadPosition());
            }
            else if (Main.Ticked - _lastRagdollTime < 10)
            {
                return;
            }
            else if (IsRagdoll)
            {
                var helper = new GTA.NaturalMotion.ApplyImpulseHelper(MainPed);
                var head = MainPed.Bones[Bone.SkelHead];
                var rightFoot = MainPed.Bones[Bone.SkelRightFoot];
                var leftFoot = MainPed.Bones[Bone.SkelLeftFoot];
                Vector3 amount;
                // 20:head, 3:left foot, 6:right foot, 17:right hand, 

                amount = 20 * (Predict(HeadPosition) - head.Position);
                if (amount.Length() > 50) { amount = amount.Normalized * 50; }
                helper.EqualizeAmount = 1;
                helper.PartIndex = 20;
                helper.Impulse = amount;
                helper.Start();
                helper.Stop();

                amount = 20 * (Predict(RightFootPosition) - rightFoot.Position);
                if (amount.Length() > 50) { amount = amount.Normalized * 50; }
                helper.EqualizeAmount = 1;
                helper.PartIndex = 6;
                helper.Impulse = amount;
                helper.Start();
                helper.Stop();

                amount = 20 * (Predict(LeftFootPosition) - leftFoot.Position);
                if (amount.Length() > 50) { amount = amount.Normalized * 50; }
                helper.EqualizeAmount = 1;
                helper.PartIndex = 3;
                helper.Impulse = amount;
                helper.Start();
                helper.Stop();
            }
            else
            {
                // localRagdoll
                var force = Velocity - MainPed.Velocity + 5 * dist * (predicted - MainPed.ReadPosition());
                if (force.Length() > 20) { force = force.Normalized * 20; }
                MainPed.ApplyForce(force);
            }
        }

        /// <summary>Fixed to a vehicle or person instead of moving on its own.</summary>
        private void DisplayHeld(Entity parent, Vector3 offset, Vector3 angles, bool sitting)
        {
            Hold(MainPed, parent, offset, angles);
            if (sitting != _sitting && !sitting) { Riding.StopSitting(MainPed); }
            _sitting = sitting;
            if (sitting) { Riding.Sit(MainPed); return; }
            if (IsReloading)
            {
                if (!MainPed.IsTaskActive(TaskType.CTaskReloadGun)) { MainPed.Task.ReloadWeapon(); }
            }
            else if (IsAiming)
            {
                MainPed.Task.AimGunAtPosition(AimCoords, 1000);
                _aimedHeld = true;
            }
            else if (_aimedHeld)
            {
                MainPed.Task.ClearAll();
                _aimedHeld = false;
            }
        }
        private bool _sitting, _aimedHeld;

        private void StopHolding()
        {
            if (_sitting) { Riding.StopSitting(MainPed); }
            _sitting = _aimedHeld = false;
            LetGo(MainPed);
        }

        /// <summary>Somebody on our side is in the seat this one is said to be in. They mustn't throw each other out.</summary>
        private bool SeatTakenByFriend()
        {
            var other = CurrentVehicle.MainVehicle.GetPedOnSeat(Seat);
            if (other == null || other == MainPed || !other.Exists() || other.IsDead) { return false; }
            return other == Main.P || EntityPool.GetPedByHandle(other.Handle)?.IsFriend == true;
        }

        private void DisplayInVehicle()
        {
            if (CurrentVehicle?.MainVehicle?.Exists() != true) { return; }
            var shared = Speed == 4 && Seat >= VehicleSeat.Driver && (int)Seat < CurrentVehicle.MainVehicle.PassengerCapacity && !MainPed.IsDead && SeatTakenByFriend();
            if (shared)
            {
                if (MainPed.IsInVehicle()) { MainPed.Task.LeaveVehicle(LeaveVehicleFlags.WarpOut); return; }
                DisplayHeld(CurrentVehicle.MainVehicle, Riding.SeatSpot(CurrentVehicle.MainVehicle, (int)Seat), Vector3.Zero, true);
                return;
            }
            StopHolding();
            switch (Speed)
            {
                case 4:
                    // Between two seats there is none for a moment
                    if (Seat < VehicleSeat.Driver || (int)Seat >= CurrentVehicle.MainVehicle.PassengerCapacity) { return; }
                    if (MainPed.CurrentVehicle != CurrentVehicle.MainVehicle || MainPed.SeatIndex != Seat || (!MainPed.IsSittingInVehicle() && !MainPed.IsBeingJacked))
                    {
                        MainPed.SetIntoVehicle(CurrentVehicle.MainVehicle, Seat);
                    }
                    if (MainPed.IsOnTurretSeat())
                    {
                        // Function.Call(Hash.SET_VEHICLE_TURRET_SPEED_THIS_FRAME, MainPed.CurrentVehicle, 100);
                        Function.Call(Hash.TASK_VEHICLE_AIM_AT_COORD, MainPed.Handle, AimCoords.X, AimCoords.Y, AimCoords.Z);
                    }
                    if (MainPed.VehicleWeapon == VehicleWeaponHash.Invalid)
                    {
                        // World.DrawMarker(MarkerType.DebugSphere,AimCoords,default,default,new Vector3(0.2f,0.2f,0.2f),Color.AliceBlue);
                        if (IsAiming)
                        {
                            Function.Call(Hash.SET_DRIVEBY_TASK_TARGET, MainPed, 0, 0, AimCoords.X, AimCoords.Y, AimCoords.Z);
                            if (!_lastDriveBy)
                            {
                                _lastDriveBy = true;
                                Function.Call(Hash.TASK_DRIVE_BY, MainPed, 0, 0, AimCoords.X, AimCoords.Y, AimCoords.Z, 1, 100, 1, FiringPattern.SingleShot);
                            }
                        }
                        else if (_lastDriveBy || MainPed.IsTaskActive(TaskType.CTaskAimGunVehicleDriveBy))
                        {
                            MainPed.Task.ClearAll();
                            _lastDriveBy = false;
                        }

                    }
                    else if (MainPed.VehicleWeapon != (VehicleWeaponHash)CurrentWeaponHash)
                    {
                        MainPed.VehicleWeapon = (VehicleWeaponHash)CurrentWeaponHash;
                    }
                    break;
                case 5:
                    if (SeatTakenByFriend()) { break; }
                    if (MainPed.VehicleTryingToEnter != CurrentVehicle.MainVehicle || MainPed.GetSeatTryingToEnter() != Seat)
                    {
                        MainPed.Task.EnterVehicle(CurrentVehicle.MainVehicle, Seat, -1, 5, EnterVehicleFlags.JackAnyone);
                    }
                    break;
                case 6:
                    if (!MainPed.IsTaskActive(TaskType.CTaskExitVehicle))
                    {
                        MainPed.Task.LeaveVehicle(CurrentVehicle.Velocity.Length() > 5f ? LeaveVehicleFlags.BailOut : LeaveVehicleFlags.None);
                    }
                    break;
            }



            /*
            Function.Call(Hash.SET_PED_STEALTH_MOVEMENT, P,true, 0);
            return Function.Call<bool>(Hash.GET_PED_STEALTH_MOVEMENT, P);
            */
        }
    }
}
