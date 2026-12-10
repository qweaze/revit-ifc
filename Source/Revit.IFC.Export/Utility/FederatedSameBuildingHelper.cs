//
// ezBimOne: federated IFC export — share host IfcBuilding / IfcBuildingStorey with links.
//

using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.IFC;
using Revit.IFC.Common.Enums;
using Revit.IFC.Common.Utility;
using Revit.IFC.Export.Toolkit;

namespace Revit.IFC.Export.Utility
{
   /// <summary>
   /// Maps link levels to host storeys and orients link product placements when ExportSameBuilding.
   /// </summary>
   internal static class FederatedSameBuildingHelper
   {
      private sealed class HostStory
      {
         internal string Name;
         internal double ProjectElevation;
         internal double Height;
         internal double Elevation;
         internal IFCAnyHandle Storey;
         internal IFCAnyHandle Placement;
      }

      private static readonly List<HostStory> HostStories = new List<HostStory>();

      internal static void CaptureHostStories(ExporterIFC exporterIFC, Document hostDocument)
      {
         HostStories.Clear();
         foreach (ElementId id in ExporterCacheManager.LevelInfoCache.GetBuildingStoriesByElevation())
         {
            Level level = hostDocument.GetElement(id) as Level;
            IFCLevelInfo info = ExporterCacheManager.LevelInfoCache.GetLevelInfo(exporterIFC, id);
            if (level == null || info == null || !LevelUtil.IsBuildingStory(level))
               continue;
            HostStories.Add(new HostStory {
               Name = level.Name, ProjectElevation = level.ProjectElevation,
               Height = info.DistanceToNextLevel, Elevation = info.Elevation,
               Storey = info.GetBuildingStorey(), Placement = info.GetLocalPlacement()
            });
         }
         if (HostStories.Count == 0)
            throw new InvalidOperationException("Federated export requires at least one host building storey.");
      }

      internal static void ClearActiveLevelCache(ExporterIFC exporterIFC)
      {
         foreach (ElementId id in exporterIFC.GetLevelInfos().Keys.ToList())
            exporterIFC.RemoveBuildingStorey(id);
         ExporterCacheManager.LevelInfoCache.Clear();
      }

      internal static void Reset() => HostStories.Clear();
      internal static bool IsActive()
      {
         return ExporterStateManager.CurrentLinkId != ElementId.InvalidElementId &&
            ExporterCacheManager.ExportOptionsCache.ExportLinkedFileAs == LinkedFileExportAs.ExportSameBuilding;
      }

      internal static void MapLinkLevelsToHost(ExporterIFC exporterIFC, Document linkDocument, Transform linkTrf)
      {
         IList<Level> linkLevels = LevelUtil.FindAllLevels(linkDocument);
         int mapped = 0;
         int unmapped = 0;

         foreach (Level linkLevel in linkLevels)
         {
            if (linkLevel == null)
               continue;

            HostStory hostStory = FindHostBuildingStory(linkLevel, linkTrf);
            if (hostStory == null)
            {
               unmapped++;
               continue;
            }

            if (IFCAnyHandleUtil.IsNullOrHasNoValue(hostStory.Storey) || IFCAnyHandleUtil.IsNullOrHasNoValue(hostStory.Placement))
            {
               unmapped++;
               continue;
            }

            bool isStory = LevelUtil.IsBuildingStory(linkLevel);
            IFCLevelInfo linkInfo = IFCLevelInfo.Create(hostStory.Storey, hostStory.Placement,
               hostStory.Height, hostStory.Elevation, UnitUtil.ScaleLengthForRevitAPI(), true);
            ExporterCacheManager.LevelInfoCache.AddLevelInfo(exporterIFC, linkLevel, linkInfo, isStory);
            mapped++;
         }

         if (unmapped != 0)
            throw new InvalidOperationException("Cannot map " + unmapped + " linked levels to host storeys in " + linkDocument.Title);

         string linkTitle = string.IsNullOrEmpty(linkDocument.Title) ? linkDocument.PathName : linkDocument.Title;
         linkDocument.Application.WriteJournalComment(
            "ezBimOne IFC link building: " + linkTitle + " mapped " + mapped + " levels, unmapped " + unmapped,
            true);
      }

      internal static void TrackProductHandle(IFCAnyHandle handle)
      {
         if (!IsActive() || IFCAnyHandleUtil.IsNullOrHasNoValue(handle))
            return;
         ExporterStateManager.FederatedLinkProductHandles.Add(handle);
      }

      internal static void OrientLinkProducts(IFCFile file, Transform linkTrf)
      {
         HashSet<IFCAnyHandle> handles = ExporterStateManager.FederatedLinkProductHandles;
         if (handles == null || handles.Count == 0)
            return;

         Transform linkTotTrf = ComputeLinkTotalTransform(linkTrf);
         foreach (IFCAnyHandle handle in handles)
         {
            if (IFCAnyHandleUtil.IsNullOrHasNoValue(handle))
               continue;

            IFCAnyHandle placement = IFCAnyHandleUtil.GetObjectPlacement(handle);
            if (IFCAnyHandleUtil.IsNullOrHasNoValue(placement))
               continue;

            Transform totalTrf = ExporterUtil.GetTotalTransformFromLocalPlacement(placement);
            Transform newTotalTrf = linkTotTrf.Multiply(totalTrf);

            IFCAnyHandle parentPlacement =
               IFCAnyHandleUtil.GetInstanceAttribute(placement, "PlacementRelTo");
            Transform newRelTrf;
            if (!IFCAnyHandleUtil.IsNullOrHasNoValue(parentPlacement))
            {
               Transform parentTrf = ExporterUtil.GetTotalTransformFromLocalPlacement(parentPlacement);
               newRelTrf = parentTrf.Inverse.Multiply(newTotalTrf);
            }
            else
            {
               newRelTrf = newTotalTrf;
            }

            IFCAnyHandle newRelative = ExporterUtil.CreateAxis2Placement3D(
               file, newRelTrf.Origin, newRelTrf.BasisZ, newRelTrf.BasisX);
            GeometryUtil.SetRelativePlacement(placement, newRelative);
         }
      }

      private static HostStory FindHostBuildingStory(Level linkLevel, Transform linkTrf)
      {
         double linkWorldZ = linkTrf.OfPoint(new XYZ(0.0, 0.0, linkLevel.ProjectElevation)).Z;

         HostStory best = null;
         double bestDist = double.MaxValue;

         foreach (HostStory hostLevel in HostStories)
         {
            double dist = Math.Abs(hostLevel.ProjectElevation - linkWorldZ);
            if (dist < bestDist - 1e-9)
            {
               bestDist = dist;
               best = hostLevel;
            }
            else if (MathUtil.IsAlmostEqual(dist, bestDist) &&
               hostLevel.Name.Equals(linkLevel.Name, StringComparison.OrdinalIgnoreCase))
            {
               best = hostLevel;
            }
         }

         if (best != null && bestDist < 0.1)
            return best;

         foreach (HostStory hostLevel in HostStories)
         {
            if (hostLevel.Name.Equals(linkLevel.Name, StringComparison.OrdinalIgnoreCase))
               return hostLevel;
         }

         return null;
      }

      internal static Transform ComputeLinkTotalTransform(Transform linkTrf)
      {
         // IFC placements use export length units; Revit link origins use internal feet.
         Transform result = new Transform(linkTrf);
         result.Origin = UnitUtil.ScaleLength(linkTrf.Origin);
         return result;
      }
   }
}
