using System.Collections.Generic;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace SubwayTrackOverhaul
{
    public partial class SubwayToTrainVisualSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_TrackPrefabQuery;
        private EntityQuery m_SectionPrefabQuery;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();

            m_TrackPrefabQuery = GetEntityQuery(
                ComponentType.ReadOnly<PrefabData>(),
                ComponentType.ReadOnly<TrackData>(),
                ComponentType.ReadWrite<NetGeometrySection>()
            );

            m_SectionPrefabQuery = GetEntityQuery(
                ComponentType.ReadOnly<PrefabData>(),
                ComponentType.ReadWrite<NetSectionPiece>()
            );
        }

        protected override void OnUpdate()
        {
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);

            if (mode != GameMode.Game)
                return;

            ApplyVisualFixes();
        }

        private void ApplyVisualFixes()
        {
            Dictionary<string, Entity> sectionByName = new Dictionary<string, Entity>();
            using (NativeArray<Entity> secEntities = m_SectionPrefabQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity secEntity in secEntities)
                {
                    string name = m_PrefabSystem.GetPrefabName(secEntity);
                    if (!string.IsNullOrEmpty(name) && !sectionByName.ContainsKey(name))
                    {
                        sectionByName[name] = secEntity;
                    }
                }
            }

            Dictionary<string, Entity> replaceMap = new Dictionary<string, Entity>();
            AddMapping(replaceMap, sectionByName, "Subway Side 0", "Train Side 0");
            AddMapping(replaceMap, sectionByName, "Subway Shoulder 2", "Train Shoulder 2");
            AddMapping(replaceMap, sectionByName, "Subway Track Section 4", "Train Track Section 4");
            AddMapping(replaceMap, sectionByName, "Subway Track Twoway Section 4", "Train Track Twoway Section 4");
            AddMapping(replaceMap, sectionByName, "Subway Median 0", "Train Median 0");

            int tracksTouched = 0;

            using (NativeArray<Entity> trackEntities = m_TrackPrefabQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (Entity trackEntity in trackEntities)
                {
                    TrackData td = EntityManager.GetComponentData<TrackData>(trackEntity);
                    if ((td.m_TrackType & TrackTypes.Subway) == 0)
                        continue;

                    DynamicBuffer<NetGeometrySection> sections = EntityManager.GetBuffer<NetGeometrySection>(trackEntity);
                    bool changed = false;

                    for (int i = 0; i < sections.Length; i++)
                    {
                        NetGeometrySection gs = sections[i];
                        if (gs.m_Section == Entity.Null)
                            continue;

                        string secName = m_PrefabSystem.GetPrefabName(gs.m_Section);
                        if (replaceMap.TryGetValue(secName, out Entity targetEntity) && gs.m_Section != targetEntity)
                        {
                            gs.m_Section = targetEntity;
                            sections[i] = gs;
                            changed = true;
                        }
                    }

                    if (changed)
                    {
                        tracksTouched++;
                    }
                }
            }

            EnableShoulderTunnelTopAtStation(sectionByName, "Train Shoulder 2");

            HashSet<Entity> adjustedPieceEntities = new HashSet<Entity>();
            string[] targetSections =
            {
                "Subway Median 8",
                "Subway Median 8 - Plain",
                "RB Subway Median 8",
                "RB Subway Median 8 - Plain"
            };

            foreach (string secName in targetSections)
            {
                AdjustMedianTopOffsetsAndData(sectionByName, secName, 1.685f, adjustedPieceEntities);
            }

            Mod.log.Info($"Subway Track Overhaul applied to {tracksTouched} track prefabs.");
        }

        private void EnableShoulderTunnelTopAtStation(Dictionary<string, Entity> sectionByName, string sectionName)
        {
            if (!sectionByName.TryGetValue(sectionName, out Entity sectionEntity))
                return;

            DynamicBuffer<NetSectionPiece> pieces = EntityManager.GetBuffer<NetSectionPiece>(sectionEntity);
            for (int i = 0; i < pieces.Length; i++)
            {
                NetSectionPiece piece = pieces[i];
                if (piece.m_Piece == Entity.Null)
                    continue;

                string pieceName = m_PrefabSystem.GetPrefabName(piece.m_Piece);
                if (string.IsNullOrEmpty(pieceName) || !pieceName.Contains("Train Tunnel Top Piece 1"))
                    continue;

                piece.m_CompositionNone.m_Right &= ~CompositionFlags.Side.PrimaryStop;
                piece.m_CompositionNone.m_Left &= ~CompositionFlags.Side.PrimaryStop;
                pieces[i] = piece;
            }
        }

        private void AdjustMedianTopOffsetsAndData(
            Dictionary<string, Entity> sectionByName,
            string sectionName,
            float targetOffsetY,
            HashSet<Entity> adjustedPieceEntities)
        {
            if (!sectionByName.TryGetValue(sectionName, out Entity sectionEntity))
                return;

            DynamicBuffer<NetSectionPiece> pieces = EntityManager.GetBuffer<NetSectionPiece>(sectionEntity);
            for (int i = 0; i < pieces.Length; i++)
            {
                NetSectionPiece piece = pieces[i];
                if (piece.m_Piece == Entity.Null)
                    continue;

                string pieceName = m_PrefabSystem.GetPrefabName(piece.m_Piece);
                if (string.IsNullOrEmpty(pieceName) || !pieceName.Contains("Tunnel Top Piece 8"))
                    continue;

                piece.m_Offset.y = targetOffsetY;
                pieces[i] = piece;

                if (adjustedPieceEntities.Add(piece.m_Piece) && EntityManager.HasComponent<NetPieceData>(piece.m_Piece))
                {
                    NetPieceData npd = EntityManager.GetComponentData<NetPieceData>(piece.m_Piece);
                    npd.m_HeightRange = new Bounds1(5.1f, 6.0f);
                    npd.m_SurfaceHeights = new float4(6.0f, 6.0f, 6.0f, 6.0f);
                    EntityManager.SetComponentData(piece.m_Piece, npd);
                }
            }
        }

        private static void AddMapping(
            Dictionary<string, Entity> replaceMap,
            Dictionary<string, Entity> sectionByName,
            string sourceName,
            string targetName)
        {
            if (sectionByName.TryGetValue(targetName, out Entity targetEntity))
            {
                replaceMap[sourceName] = targetEntity;
            }
        }
    }
}
