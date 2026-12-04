using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRage.ObjectBuilders;
using VRageMath;
//using BlendTypeEnum = VRageRender.MyBillboard.BlendTypeEnum;

namespace Digi.AdvancedWelding
{
    [MyEntityComponentDescriptor(typeof(MyObjectBuilder_TerminalBlock), false, "SmallWeldPad", "LargeWeldPad")]
    public class WeldPad : MyGameLogicComponent
    {
        public const Base6Directions.Direction DirForward = Base6Directions.Direction.Up;
        public const Base6Directions.Direction DirRight = Base6Directions.Direction.Right;

        const int NotifyMaxDistanceSq = 20 * 20;

        IMyCubeBlock ThisPad;
        IMyCubeBlock OtherPad;
        IMyHudNotification Notification;
        WeldPadHandler Handler;

        public readonly List<IMySlimBlock> BlocksInTheWay = new List<IMySlimBlock>(0);
        public readonly List<IMySlimBlock> DeleteWeldPads = new List<IMySlimBlock>(0);

        public override void Init(MyObjectBuilder_EntityBase objectBuilder)
        {
            NeedsUpdate = MyEntityUpdateEnum.BEFORE_NEXT_FRAME;
        }

        public override void UpdateOnceBeforeFrame()
        {
            try
            {
                ThisPad = (IMyCubeBlock)Entity;
                if(ThisPad.CubeGrid?.Physics == null)
                    return;

                Handler = AdvancedWeldingMod.Instance.WeldPadHandler;
                Handler.Pads.Add(ThisPad);

                NeedsUpdate = MyEntityUpdateEnum.EACH_10TH_FRAME;
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
        }

        public override void Close()
        {
            try
            {
                if(Handler != null)
                {
                    Handler.Pads.Remove(ThisPad);
                    Handler.PadDraw.Remove(this);
                }

                OtherPad = null;
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
        }

        public bool SeeWeldPadInfo()
        {
            if(!AdvancedWeldingMod.IsPlayer
            || MyAPIGateway.Session.Player == null
            || ThisPad.GetUserRelationToOwner(MyAPIGateway.Session.Player.IdentityId) == MyRelationsBetweenPlayerAndBlock.Enemies)
                return false;

            // doesn't quite work for ship with LG carrying a weldpad'd block
            //IMyShipController controlled = MyAPIGateway.Session.ControlledObject as IMyShipController;
            //if(controlled != null)
            //{
            //    if(!controlled.CanControlShip)
            //        return false;

            //    if(!MyAPIGateway.GridGroups.HasConnection(controlled.CubeGrid, ThisPad.CubeGrid, GridLinkTypeEnum.Mechanical))
            //        return false;

            //    if(OtherPad != null && !MyAPIGateway.GridGroups.HasConnection(controlled.CubeGrid, OtherPad.CubeGrid, GridLinkTypeEnum.Mechanical))
            //        return false;
            //}
            //else
            {
                Vector3D camPos = MyAPIGateway.Session.Camera.WorldMatrix.Translation;
                Vector3D padPos = ThisPad.GetPosition();
                if(Vector3D.DistanceSquared(camPos, padPos) > NotifyMaxDistanceSq)
                    return false;
            }

            return true;
        }

        void SetPadStatus(string text, string font, int aliveTime = 200)
        {
            try
            {
                if(!SeeWeldPadInfo())
                    return;

                if(Notification == null)
                {
                    Notification = MyAPIGateway.Utilities.CreateNotification(text, aliveTime, font);
                }
                else
                {
                    Notification.Hide(); // required since SE v1.194
                    Notification.Font = font;
                    Notification.Text = text;
                    Notification.AliveTime = aliveTime;
                }

                Notification.Show();
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
        }

        string LastLogged;
        void LogStatusNoRepeat(string message)
        {
            if(LastLogged != message)
            {
                LastLogged = message;
                Log.Info(message);
            }
        }

        public override void UpdateAfterSimulation10()
        {
            try
            {
                BlocksInTheWay.Clear();
                DeleteWeldPads.Clear();

                if(Handler.Pads.Count <= 1)
                    return;

                if(!ThisPad.IsWorking)
                    return;

                if(OtherPad != null && (OtherPad.Closed || OtherPad.MarkedForClose || OtherPad.CubeGrid?.Physics == null || !OtherPad.IsWorking))
                {
                    OtherPad = null;
                    return;
                }

                bool isMaster = (OtherPad == null ? true : ThisPad.EntityId > OtherPad.EntityId);
                if(!isMaster)
                    return; // only one pad 'thinks'

                IMyCubeGrid padGrid = ThisPad.CubeGrid;

                MatrixD padMatrix = ThisPad.WorldMatrix;
                Vector3D padForward = padMatrix.GetDirectionVector(DirForward);
                Vector3D padPos = padMatrix.Translation + padForward * -(padGrid.GridSize / 2);

                //MyTransparentGeometry.AddPointBillboard(MyStringId.GetOrCompute("WhiteDot"), Color.Lime, padPos, 0.1f, 0, blendType: BlendTypeEnum.AdditiveTop);

                if(OtherPad == null)
                {
                    double minDistance = (ThisPad.CubeGrid.GridSize * ThisPad.CubeGrid.GridSize);

                    IMyCubeBlock closestPad = null;
                    WeldPad closestLogic = null;
                    double closestDistSq = double.MaxValue;

                    foreach(IMyCubeBlock p in Handler.Pads)
                    {
                        if(p.EntityId == ThisPad.EntityId
                        || p.CubeGrid == ThisPad.CubeGrid
                        || p.CubeGrid?.Physics == null
                        || p.CubeGrid.GridSizeEnum != padGrid.GridSizeEnum
                        || (padGrid.IsStatic && p.CubeGrid.IsStatic)
                        || !p.IsWorking)
                            continue;

                        Vector3D pForward = p.WorldMatrix.GetDirectionVector(DirForward);

                        // not pointed at eachother, skip
                        if(Vector3D.Dot(pForward, padForward) > -0.5)
                            continue;

                        WeldPad otherLogic = p.GameLogic.GetAs<WeldPad>();
                        if(otherLogic == null)
                            continue;

                        Vector3D otherPos = p.WorldMatrix.Translation + (pForward * -(p.CubeGrid.GridSize / 2));
                        double distSq = Vector3D.DistanceSquared(padPos, otherPos);

                        //MyTransparentGeometry.AddPointBillboard(MyStringId.GetOrCompute("WhiteDot"), Color.Red, otherPos, 0.1f, 0, blendType: BlendTypeEnum.AdditiveTop);

                        if(distSq < closestDistSq && distSq <= minDistance)
                        {
                            closestDistSq = distSq;
                            closestPad = p;
                            closestLogic = otherLogic;
                        }
                    }

                    if(closestPad == null)
                        return;

                    OtherPad = closestPad;
                    closestLogic.OtherPad = ThisPad;
                }

                Vector3D otherPadPos = OtherPad.WorldMatrix.Translation + (-OtherPad.WorldMatrix.GetDirectionVector(DirForward) * (OtherPad.CubeGrid.GridSize / 2));
                double distanceSquared = Vector3D.DistanceSquared(padPos, otherPadPos);
                if(distanceSquared > OtherPad.CubeGrid.GridSize * OtherPad.CubeGrid.GridSize)
                {
                    WeldPad otherLogic = OtherPad.GameLogic.GetAs<WeldPad>();
                    otherLogic.OtherPad = null;

                    OtherPad = null;
                    return;
                }

                IMyCubeGrid otherGrid = OtherPad.CubeGrid;
                double axisDot = Math.Round(Vector3D.Dot(ThisPad.WorldMatrix.Up, OtherPad.WorldMatrix.Up), 2);
                double rollDot = Math.Round(Vector3D.Dot(ThisPad.WorldMatrix.Right, OtherPad.WorldMatrix.GetDirectionVector(OtherPad.WorldMatrix.GetClosestDirection(ThisPad.WorldMatrix.Right))), 2);

                double distReq = (padGrid.GridSizeEnum == MyCubeSize.Large ? 0.5 : 0.25);
                double dist = Math.Sqrt(distanceSquared) - distReq;

                // just like mergeblocks do it, this does make the message a bit misleading though...
                if(ThisPad.CubeGrid.IsNpcSpawnedGrid != OtherPad.CubeGrid.IsNpcSpawnedGrid)
                {
                    SetPadStatus("WeldPad: Cannot merge player-owned with NPC-owned grids!", MyFontEnum.Red, 1000);
                    LogStatusNoRepeat($"Grids IsNpcSpawnedGrid differs: '{ThisPad.CubeGrid.DisplayName}' NPC:{ThisPad.CubeGrid.IsNpcSpawnedGrid} vs '{OtherPad.CubeGrid.DisplayName}' NPC:{OtherPad.CubeGrid.IsNpcSpawnedGrid}");
                    return;
                }

                if(dist <= 0 && axisDot == -1.0 && rollDot == 1.0)
                {
                    if(!CanMergeCubes(ThisPad, OtherPad, MergeHandler.CalculateOffset(ThisPad, OtherPad), BlocksInTheWay, DeleteWeldPads))
                    {
                        //bool otherWeldPadsInTheWay = false;
                        //foreach(IMySlimBlock block in DrawInTheWay)
                        //{
                        //    if(IsWeldPad(block.BlockDefinition.Id))
                        //    {
                        //        otherWeldPadsInTheWay = true;
                        //        break;
                        //    }
                        //}

                        //if(otherWeldPadsInTheWay)
                        //    SetToolStatus("WeldPad: Can't merge, other weld pads in the way, use only one pair!", MyFontEnum.Red, 1000);
                        //else

                        SetPadStatus("WeldPad: Can't merge, some blocks would overlap!", MyFontEnum.Red, 1000);

                        if(!Handler.PadDraw.Contains(this))
                            Handler.PadDraw.Add(this);

                        return;
                    }

                    //if(MyAPIGateway.GridGroups.HasConnection(pad.CubeGrid, otherPad.CubeGrid, GridLinkTypeEnum.Physical))
                    //{
                    //    SetToolStatus("WeldPad: Can't merge physically connected grids!", MyFontEnum.Red, 1000);
                    //    return;
                    //}

                    //SetToolStatus("WeldPad: Succesfully fake merged", MyFontEnum.Green, 1000);
                    //return;

                    if(!MyAPIGateway.Multiplayer.IsServer)
                    {
                        LogStatusNoRepeat("Merge checks out clientside, waiting for server...");
                    }
                    else
                    {
                        LogStatusNoRepeat($"Queued for merge {padGrid} and {otherGrid}");

                        AdvancedWeldingMod.Instance.MergeHandler.ScheduleMerge(ThisPad, OtherPad);

                        padGrid.RemoveBlock(ThisPad.SlimBlock);
                        otherGrid.RemoveBlock(OtherPad.SlimBlock);

                        // remove other weldpads that get in the way
                        foreach(IMySlimBlock block in DeleteWeldPads)
                        {
                            block.CubeGrid.RemoveBlock(block);
                            LogStatusNoRepeat($"   removed weldpad that was in the way at {block.Position.ToString()} on {block.CubeGrid.ToString()}");
                        }
                    }

                    WeldPad otherLogic = OtherPad.GameLogic.GetAs<WeldPad>();
                    otherLogic.OtherPad = null;

                    OtherPad = null;

                    SetPadStatus("WeldPad: Succesfully merged", MyFontEnum.Green, 1000);
                }
                else
                {
                    // double dist = Math.Abs(((distSq - distReq) - pad.CubeGrid.GridSize) / pad.CubeGrid.GridSize) * 100;
                    double axisDist = 100 - ((Math.Abs(axisDot - -1.0) / 2) * 100);
                    double rollDist = 100 - ((Math.Abs(rollDot - 1.0) / 2) * 100);

                    SetPadStatus($"WeldPad: Distance = {Math.Max(dist, 0).ToString("0.00")}m, axis = {axisDist.ToString("0.00")}%, roll = {rollDist.ToString("0.00")}%", MyFontEnum.Blue);

                    //MyAPIGateway.Utilities.ShowNotification("[debug] offset="+AdvancedWelding.CalculateOffset(padGrid, otherGrid, pad)+"; offset2="+AdvancedWelding.CalculateOffset(otherGrid, padGrid, otherPad), 160, MyFontEnum.Blue);
                    //MyAPIGateway.Utilities.ShowNotification("[debug] offset="+AdvancedWelding.CalculateOffset(pad, otherPad)+"; offset2="+AdvancedWelding.CalculateOffset(otherPad, pad), 160, MyFontEnum.Blue);

                    //MyAPIGateway.Utilities.ShowNotification("[debug] dist="+Math.Round(Math.Sqrt(distSq), 3), 160, MyFontEnum.Blue);
                    //MyAPIGateway.Utilities.ShowNotification("[debug] distSq="+Math.Round(distSq, 2)+"; axis="+axisDot+"; rotation="+rotationDot, 160, MyFontEnum.Blue);

                    // magnetism...
                    //Vector3D dir = (otherPos - pos);

                    //if(!padGrid.IsStatic)
                    //    padGrid.Physics.AddForce(MyPhysicsForceType.APPLY_WORLD_FORCE, dir * 5 * otherPad.Mass, pos, null);

                    //if(!otherGrid.IsStatic)
                    //    otherGrid.Physics.AddForce(MyPhysicsForceType.APPLY_WORLD_FORCE, -dir * 5 * pad.Mass, otherPos, null);
                }
            }
            catch(Exception e)
            {
                Log.Error(e);
            }
        }

        static bool CanMergeCubes(IMyCubeBlock padA, IMyCubeBlock padB, Vector3I gridOffset, List<IMySlimBlock> blocksOverlapping, List<IMySlimBlock> weldPadsOverlapping)
        {
            blocksOverlapping.Clear();
            try
            {
                IMyCubeGrid gridA = padA.CubeGrid;
                IMyCubeGrid gridB = padB.CubeGrid;
                MyCubeGrid internalGridB = (MyCubeGrid)gridB;

                MatrixI transform = gridA.CalculateMergeTransform(gridB, gridOffset);

                bool result = true;

                foreach(IMySlimBlock slimGridB in internalGridB.GetBlocks()) // get blocks without intermediary lists
                {
                    if(slimGridB.FatBlock == padB)
                        continue; // skip the involved weld pad

                    IMyCubeBlock fatGridB = slimGridB.FatBlock; // can be null for deformable armor

                    if(fatGridB?.GameLogic?.GetAs<WeldPad>() != null)
                    {
                        weldPadsOverlapping.Add(slimGridB);
                        continue; // skip other weldpads
                    }

                    Vector3I min = slimGridB.Min;
                    Vector3I max = slimGridB.Max;
                    var iterator = new Vector3I_RangeIterator(ref min, ref max);
                    do
                    {
                        Vector3I posGridB = iterator.Current;
                        Vector3I posGridA = Vector3I.Transform(posGridB, transform);
                        iterator.MoveNext();

                        IMySlimBlock slimGridA = gridA.GetCubeBlock(posGridA);

                        if(slimGridA == null)
                            continue; // no block, no overlap, skip

                        #region Conditions to skip overlaps
                        if(slimGridA.FatBlock == padA)
                            continue; // skip the involved weld pad

                        IMyCubeBlock fatGridA = slimGridA.FatBlock; // can be null for deformable armor

                        if(fatGridA?.GameLogic?.GetAs<WeldPad>() != null)
                        {
                            weldPadsOverlapping.Add(slimGridA);
                            continue; // skip other weldpads
                        }

                        // the game added this check in the past few years
                        IMyPistonBase pistonBase = (fatGridA as IMyPistonBase) ?? (fatGridB as IMyPistonBase);
                        IMyPistonTop pistonTop = (fatGridA as IMyPistonTop) ?? (fatGridB as IMyPistonTop);
                        if(pistonBase != null && pistonTop != null)
                        {
                            bool skip = (pistonTop.Base != null && pistonTop.Base.EntityId == pistonBase.EntityId)
                                     || (pistonBase.Top != null && pistonBase.Top.EntityId == pistonTop.EntityId);
                            if(skip)
                                continue;
                        }
                        #endregion

                        // if it reaches here it means the blocks are overlapping!

                        blocksOverlapping.Add(slimGridA);
                        blocksOverlapping.Add(slimGridB);
                        result = false; // mark result but continue to get all overlapping ones for printing
                    }
                    while(iterator.IsValid());
                }

                return result;
            }
            catch(Exception e)
            {
                Log.Error(e);
            }

            return false;
        }
    }
}