using FractalPlatform.Common.Debuging;
using FractalPlatform.Database.Dimensions;
using FractalPlatform.Database.Engine;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Order, number and time of calls of dimensions.
    /// </summary>
    public static class DimensionsProfiler
    {
        /// <summary>
        /// Turns profiling on for collections or for the whole database, it works for all sessions until it is turned off.
        /// </summary>
        public static JObject SetScope(
            Context context,
            ProfileDimensionsRequest request)
        {
            var names = request.Collections.Select(x => FindCollection(
                context,
                x).Name).ToList();

            var scope = !request.Enabled ? null :
                        names.Count > 0 ? ProfilerScope.ForCollections(names) :
                        ProfilerScope.AllCollections;

            DebugManager.SetProfilerScope(
                context.Application.Name,
                scope);

            var result = new JObject { ["ok"] = true };

            result.Merge(ReadScope(context));

            return result;
        }

        private static JObject ReadScope(Context context)
        {
            var scope = DebugManager.GetProfilerScope(context.Application.Name);

            return new JObject
            {
                ["enabled"] = scope != null,
                ["collections"] = scope == null ? new JArray() :
                                  scope.IsAllCollections ? "all" :
                                  new JArray(scope.Collections)
            };
        }

        /// <param name="profile">Tree of calls of the last action</param>
        /// <param name="minMs">Shorter calls are not shown</param>
        public static JObject Read(
            Context context,
            string action,
            CallNode profile,
            double minMs)
        {
            var result = ReadScope(context);

            if (!(bool)result["enabled"])
            {
                throw new ApiException("Profiling of dimensions is turned off. Call POST /profile/dimensions with {\"collections\":[\"Name\"]} or {} for the whole database, then repeat the action.");
            }

            var summary = profile.GetAll()
                                 .Where(x => x.IsDimension)
                                 .GroupBy(x => x.Target)
                                 .Select(x => new
                                 {
                                     Name = x.Key,
                                     Count = x.Sum(y => y.Count),
                                     SelfMs = x.Sum(y => y.SelfMs)
                                 })
                                 .OrderByDescending(x => x.SelfMs)
                                 .Select(x => new JObject
                                 {
                                     ["dimension"] = x.Name,
                                     ["count"] = x.Count,
                                     ["selfMs"] = Round(x.SelfMs)
                                 });

            result["action"] = action;
            result["summary"] = new JArray(summary);
            result["calls"] = ReadNodes(
                profile,
                minMs);

            return result;
        }

        private static JArray ReadNodes(
            CallNode parent,
            double minMs)
        {
            var nodes = parent.Children.Where(x => x.HasDimensions && x.TotalMs >= minMs);

            return new JArray(nodes.Select(x => ReadNode(
                x,
                minMs)));
        }

        private static JObject ReadNode(
            CallNode node,
            double minMs)
        {
            var result = new JObject
            {
                [node.IsDimension ? "dimension" : "call"] = node.Name,
                ["count"] = node.Count,
                ["ms"] = Round(node.TotalMs),
                ["selfMs"] = Round(node.SelfMs)
            };

            if (node.Stopped > 0)
            {
                result["stopped"] = node.Stopped;
            }

            var inside = ReadNodes(
                node,
                minMs);

            if (inside.Count > 0)
            {
                result["inside"] = inside;
            }

            return result;
        }

        /// <summary>
        /// Order of dimensions by the settings of the collection, nothing is executed.
        /// </summary>
        /// <param name="form">Opened form of this collection, null when it is not opened</param>
        /// <param name="operation">Null returns all operations which have dimensions</param>
        public static JObject ReadOrder(
            Context context,
            string collectionName,
            Collection form,
            string operation)
        {
            var collection = FindCollection(
                context,
                collectionName);

            return new JObject
            {
                ["collection"] = collection.Name,
                ["form"] = form != null ? ReadOrder(
                    context,
                    form,
                    ExecutionSideType.Frontend,
                    operation) : null,
                ["database"] = ReadOrder(
                    context,
                    collection,
                    ExecutionSideType.Backend,
                    operation)
            };
        }

        private static JObject ReadOrder(
            Context userContext,
            Collection collection,
            ExecutionSideType side,
            string operation)
        {
            var result = new JObject();

            if (collection.DocumentStorage is not DimensionStorage storage)
            {
                return result;
            }

            var context = userContext.Clone();

            context.ExecutionSide = side;

            var order = storage.GetCallOrder(context);

            if (operation != null && !order.Keys.Contains(operation, StringComparer.OrdinalIgnoreCase))
            {
                throw new ApiException($"Unknown operation '{operation}'. Operations: {string.Join(", ", order.Keys)}.");
            }

            foreach (var (name, steps) in order)
            {
                if (operation != null ? name.Equals(operation, StringComparison.OrdinalIgnoreCase) : steps.Count > 1)
                {
                    result[name] = string.Join(" > ", steps);
                }
            }

            return result;
        }

        private static Collection FindCollection(
            Context context,
            string name)
        {
            var collections = context.GetDatabase().Collections;

            return collections.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ??
                   throw new ApiException($"Collection '{name}' is not found in the database. Collections: {string.Join(", ", collections.Select(x => x.Name))}.");
        }

        private static double Round(double value) => Math.Round(value, 2);
    }
}
