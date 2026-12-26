using GTA;
using GTA.Math;
using GTA.Native;
using LemonUI;
using Lidgren.Network;
using RageCoop.Core;
using System;
using System.Dynamic;

namespace RageCoop.Client
{
    internal static class SyncEvents
    {
        #region TRIGGER
        public static void TriggerPedKilled(SyncedPed victim)
        {
            Networking.SendSync(new Packets.PedKilled() { VictimID = victim.ID }, ConnectionChannel.SyncEvents, NetDeliveryMethod.ReliableOrdered);
        }

        public static void TriggerRemoved(SyncedEntity e)
        {
            if (!Networking.IsOnServer) { return; }
            Networking.SendSync(new Packets.EntityRemoved() { ID = e.ID, OwnerID = Main.LocalPlayerID },
                ConnectionChannel.SyncEvents, NetDeliveryMethod.ReliableOrdered);
        }

        public static void TriggerChangeOwner(int vehicleID, int newOwnerID)
        {

            Networking.SendSync(new Packets.OwnerChanged()
            {
                ID = vehicleID,
                NewOwnerID = newOwnerID,
            }, ConnectionChannel.SyncEvents, NetDeliveryMethod.ReliableOrdered);

        }

        public static void TriggerBulletShot(uint hash, SyncedPed owner, Vector3 impactPosition)
        {
            // Main.Logger.Trace($"bullet shot:{(WeaponHash)hash}");


            var start = owner.MainPed.GetMuzzlePosition();
            if (owner.MainPed.IsOnTurretSeat()) { start = owner.MainPed.Bones[Bone.SkelHead].Position; }
            if (start.DistanceTo(impactPosition) > 10)
            {
                // Reduce latency
                start = impactPosition - (impactPosition - start).Normalized * 10;
            }
            Networking.SendBullet(start, impactPosition, hash, owner.ID);
        }

        public static void TriggerVehBulletShot(uint hash, Vehicle veh, SyncedPed owner)
        {

            int i;
            // ANNIHL
            if (veh.Model.Hash == 837858166)
            {
                Networking.SendVehicleBullet(hash, owner, veh.Bones[35]);
                Networking.SendVehicleBullet(hash, owner, veh.Bones[36]);
                Networking.SendVehicleBullet(hash, owner, veh.Bones[37]);
                Networking.SendVehicleBullet(hash, owner, veh.Bones[38]);
            }
            else if ((i = veh.GetMuzzleIndex()) != -1)
            {
                Networking.SendVehicleBullet(hash, owner, veh.Bones[i]);
            }
            else
            {
                Main.Logger.Warning($"Failed to get muzzle info for vehicle:{veh.DisplayName}");
            }
        }
        public static void TriggerNozzleTransform(int vehID, bool hover)
        {
            Networking.SendSync(new Packets.NozzleTransform() { VehicleID = vehID, Hover = hover }, ConnectionChannel.SyncEvents);
        }

        #endregion

        #region HANDLE

        public static ParticleEffectAsset CorePFXAsset = new ParticleEffectAsset("core");
        private static WeaponAsset _weaponAsset = default;
        private static uint _lastWeaponHash;

        private static void HandlePedKilled(Packets.PedKilled p)
        {
            var victim = EntityPool.GetPedByID(p.VictimID);
            // Losing them fails the mission, and friendly fire is off
            if (victim?.IsLocal == true && victim.OnOurSide) { CrashTrail.Note($"Ally {p.VictimID} reported dead by another player, ignored"); return; }
            CrashTrail.Note($"Ped {p.VictimID} was killed by another player");
            victim?.MainPed?.Kill();
        }
        private static void HandleOwnerChanged(Packets.OwnerChanged p)
        {
            var v = EntityPool.GetVehicleByID(p.ID);
            var ped = v == null ? EntityPool.GetPedByID(p.ID) : null;
            var e = (SyncedEntity)v ?? ped;
            if (e == null || e.OwnerID == p.NewOwnerID) { return; }
            if (p.NewOwnerID != Main.LocalPlayerID)
            {
                WorldSync.BecomeRemote(e, p.NewOwnerID);
            }
            else if (v != null ? v.MainVehicle?.Exists() == true : ped.MainPed?.Exists() == true)
            {
                WorldSync.BecomeLocal(e);
            }
            else
            {
                // Given to us, but it never loaded here. Removing a local entity tells the others.
                e.OwnerID = p.NewOwnerID;
                if (v != null) { EntityPool.RemoveVehicle(v.ID, "Never loaded"); }
                else { EntityPool.RemovePed(ped.ID, "Never loaded"); }
            }
        }
        private static void HandleEntityRemoved(Packets.EntityRemoved p)
        {
            var e = (SyncedEntity)EntityPool.GetVehicleByID(p.ID) ?? EntityPool.GetPedByID(p.ID);
            if (e != null && e.OwnerID != p.OwnerID) { return; } // It changed hands in the meantime
            WorldSync.Bury(p.ID);
            if (e != null) { WorldSync.DropRemote(e, "Removed by owner"); }
        }
        private static void HandleNozzleTransform(Packets.NozzleTransform p)
        {
            EntityPool.GetVehicleByID(p.VehicleID)?.MainVehicle?.SetNozzleAngel(p.Hover ? 1 : 0);
        }
        private static void HandleBulletShot(Vector3 start, Vector3 end, uint weaponHash, int ownerID)
        {
            Ped ped = EntityPool.GetPedByID(ownerID)?.MainPed;
            if (ped == null)
            {
                return;
            }
            Vector3 position = Game.Player.Character.Position;
            float num = start.DistanceToSquared(position);
            // Shots decide damage in the target owner's game, so they matter even when the owner is far off (200 m)
            if (num > 40000f)
            {
                return;
            }
            switch (weaponHash)
            {
                // Minigun, not working for some reason
                case (uint)WeaponHash.Minigun:
                    weaponHash = 1176362416;
                    break;

                // Valkyire, not working for some reason
                case 2756787765:
                    weaponHash = 1176362416;
                    break;

                // Tampa3, not working for some reason
                case 3670375085:
                    weaponHash = 1176362416;
                    break;

                // Ruiner2, not working for some reason
                case 50118905:
                    weaponHash = 1176362416;
                    break;

                // SAVAGE
                case 1638077257:
                    weaponHash = (uint)VehicleWeaponHash.PlayerLazer;
                    break;

                case (uint)VehicleWeaponHash.PlayerBuzzard:
                    weaponHash = 1176362416;
                    break;
            }

            
            if (ped == null) { return; /* p = Game.Player.Character; Main.Logger.Warning("Failed to find owner for bullet"); */ }
            if (!CorePFXAsset.IsLoaded) { CorePFXAsset.Request(); }
            if (_lastWeaponHash != weaponHash)
            {
                _weaponAsset.MarkAsNoLongerNeeded();
                _weaponAsset = new WeaponAsset(weaponHash);
                _lastWeaponHash = weaponHash;
            }
            if (!_weaponAsset.IsLoaded) { _weaponAsset.Request(); }

            Prop w;
            if (((w = ped.Weapons.CurrentWeaponObject) != null) && (ped.VehicleWeapon == VehicleWeaponHash.Invalid))
            {
                if (ped.Weapons.Current.Components.GetSuppressorComponent().Active)
                {
                    //play suppressed sound
                    int soundId = SoundIdPool.GetSoundId();
                    WeaponHash currentWeapon = (WeaponHash)weaponHash;
                    switch (currentWeapon.GetWeaponGroup())
                    {
                        case WeaponGroup.Pistol:
                        case WeaponGroup.Sniper:
                        case WeaponGroup.Shotgun:
                        case WeaponGroup.Thrown:
                        case WeaponGroup.Heavy:
                        case WeaponGroup.FireExtinguisher:
                        case WeaponGroup.DigiScanner:
                        case WeaponGroup.PetrolCan:
                        case WeaponGroup.Unarmed:
                        case WeaponGroup.Melee:
                        case WeaponGroup.Stungun:
                            break;//dont play gunshot sound for these weapons
                        default:
                            Function.Call(Hash.PLAY_SOUND_FROM_ENTITY, soundId, "FRANKLIN_GUN_MASTER", ped, 0, 0, 0);
                            break;
                    }
                }
                else
                {
                    int soundId = SoundIdPool.GetSoundId();
                    WeaponHash currentWeapon = (WeaponHash)weaponHash;
                    switch (currentWeapon.GetWeaponGroup())
                    {
                     case WeaponGroup.Pistol:
                     case WeaponGroup.Sniper:
                     case WeaponGroup.Shotgun:
                     case WeaponGroup.Thrown:
                     case WeaponGroup.Heavy:
                        case WeaponGroup.FireExtinguisher:
                        case WeaponGroup.DigiScanner:
                        case WeaponGroup.PetrolCan:
                        case WeaponGroup.Unarmed:
                        case WeaponGroup.Melee:
                        case WeaponGroup.Stungun:
                            break;//dont play gunshot sound for these weapons
                default:
                    Function.Call(Hash.PLAY_SOUND_FROM_ENTITY, soundId, "Pimp_Gunshot", ped, "CAR_STEAL_2_SOUNDSET", 0, 0);
                    break;
                     }
                }
            }



            
            
            Function.Call(Hash.SET_PED_SHOOTS_AT_COORD,ped,end.X,end.Y,end.Z,true);//much better method of syncing gunshots
            
            
           
        }
        public static void HandleVehicleBulletShot(Packets.VehicleBulletShot p)
        {
            HandleBulletShot(p.StartPosition, p.EndPosition, p.WeaponHash, p.OwnerID);
            // The shooter's ped may not exist locally yet, and not every vehicle has bone 35.
            var v = EntityPool.GetPedByID(p.OwnerID)?.MainPed?.CurrentVehicle;
            if (v == null || !v.Exists()) { return; }
            var b = v.Bones[p.Bone];
            var up = v.Bones.Count > 35 ? v.Bones[35].UpVector : v.UpVector;
            World.CreateParticleEffectNonLooped(CorePFXAsset,
                WeaponUtil.GetFlashFX((WeaponHash)p.WeaponHash),
                b.Position, b.ForwardVector.ToEulerRotation(up), 1);
        }
        public static void HandleEvent(PacketType type, NetIncomingMessage msg)
        {
            switch (type)
            {
                case PacketType.BulletShot:
                    {
                        Packets.BulletShot p = new Packets.BulletShot();
                        p.Deserialize(msg);
                        HandleBulletShot(p.StartPosition, p.EndPosition, p.WeaponHash, p.OwnerID);
                        break;
                    }
                case PacketType.VehicleBulletShot:
                    {
                        HandleVehicleBulletShot(msg.GetPacket<Packets.VehicleBulletShot>());
                        break;
                    }
                case PacketType.OwnerChanged:
                    {
                        HandleOwnerChanged(msg.GetPacket<Packets.OwnerChanged>());
                    }
                    break;
                case PacketType.EntityRemoved:
                    {
                        HandleEntityRemoved(msg.GetPacket<Packets.EntityRemoved>());
                    }
                    break;
                case PacketType.StoryState:
                    StorySync.Receive(msg.GetPacket<Packets.StoryState>());
                    break;
                case PacketType.WorldState:
                    StorySync.Receive(msg.GetPacket<Packets.WorldState>());
                    break;
                case PacketType.StoryAction:
                    StorySync.Receive(msg.GetPacket<Packets.StoryAction>());
                    break;
                case PacketType.DoorSync:
                    {
                        DoorSync.Receive(msg.GetPacket<Packets.DoorSync>());
                    }
                    break;
                case PacketType.PedKilled:
                    {
                        HandlePedKilled(msg.GetPacket<Packets.PedKilled>());
                    }
                    break;
                case PacketType.NozzleTransform:
                    {
                        HandleNozzleTransform(msg.GetPacket<Packets.NozzleTransform>());
                        break;
                    }
            }
            Networking.Peer.Recycle(msg);
        }

        #endregion

        #region CHECK EVENTS


        public static void Check(SyncedPed c)
        {
            Ped subject = c.MainPed;

            // Check bullets
            if (subject.IsShooting)
            {
                if (!subject.IsUsingProjectileWeapon())
                {
                    int i = 0;
                    Func<bool> getBulletImpact = (() =>
                    {
                        Vector3 endPos = subject.LastWeaponImpactPosition;
                        if (endPos == default)
                        {
                            if (++i <= 5) { return false; }

                            endPos = subject.GetAimCoord();
                            if (subject.IsInVehicle() && subject.VehicleWeapon != VehicleWeaponHash.Invalid)
                            {
                                if (subject.IsOnTurretSeat())
                                {
                                    TriggerBulletShot((uint)subject.VehicleWeapon, c, endPos);
                                }
                                else
                                {
                                    TriggerVehBulletShot((uint)subject.VehicleWeapon, subject.CurrentVehicle, c);
                                }
                            }
                            else
                            {
                                TriggerBulletShot((uint)subject.Weapons.Current.Hash, c, endPos);
                            }
                            return true;
                        }

                        if (subject.IsInVehicle() && subject.VehicleWeapon != VehicleWeaponHash.Invalid)
                        {
                            if (subject.IsOnTurretSeat())
                            {
                                TriggerBulletShot((uint)subject.VehicleWeapon, c, endPos);
                            }
                            else
                            {
                                TriggerVehBulletShot((uint)subject.VehicleWeapon, subject.CurrentVehicle, c);
                            }
                        }
                        else
                        {
                            TriggerBulletShot((uint)subject.Weapons.Current.Hash, c, endPos);
                        }

                        return true;
                    });

                    if (!getBulletImpact())
                    {
                        Main.QueueAction(getBulletImpact);
                    }
                }
                else if (subject.VehicleWeapon == VehicleWeaponHash.Tank && subject.LastWeaponImpactPosition != default)
                {
                    TriggerBulletShot((uint)VehicleWeaponHash.Tank, c, subject.LastWeaponImpactPosition);
                }
            }
        }

        public static void Check(SyncedVehicle v)
        {
            if (v.MainVehicle == null || !v.MainVehicle.HasNozzle())
            {
                return;
            }

            if ((v.LastNozzleAngle == 1) && (v.MainVehicle.GetNozzleAngel() != 1))
            {
                TriggerNozzleTransform(v.ID, false);
            }
            else if ((v.LastNozzleAngle == 0) && (v.MainVehicle.GetNozzleAngel() != 0))
            {
                TriggerNozzleTransform(v.ID, true);
            }
            v.LastNozzleAngle = v.MainVehicle.GetNozzleAngel();
        }
        #endregion
    }
}
