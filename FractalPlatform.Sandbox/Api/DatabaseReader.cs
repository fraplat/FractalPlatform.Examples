using FractalPlatform.Common.Enums;
using FractalPlatform.Database.Engine;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;

namespace FractalPlatform.Sandbox.Api
{
    /// <summary>
    /// Reads stored data of the database, not what a form shows.
    /// </summary>
    public static class DatabaseReader
    {
        private const int DEFAULT_TAKE = 100;

        public static JObject ReadCollections(Context userContext)
        {
            var context = CreateContext(userContext);

            var database = userContext.GetDatabase();

            var collections = database.Collections.Select(x => new JObject
            {
                ["name"] = x.Name,
                ["documents"] = GetDocIDs(
                    context,
                    x).Length,
                ["dimensions"] = new JArray(x.GetDimensions()
                                             .Where(y => y.DimensionType != DimensionType.Document && y.Storage != null && !y.Storage.IsEmpty)
                                             .Select(y => y.DimensionType.ToString())
                                             .Distinct())
            });

            return new JObject
            {
                ["database"] = database.Name,
                ["collections"] = new JArray(collections)
            };
        }

        public static JObject ReadDocuments(
            Context userContext,
            string name,
            uint? docID,
            int skip,
            int? take)
        {
            var collections = userContext.GetDatabase().Collections;

            var collection = collections.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

            if (collection == null)
            {
                throw new ApiException($"Collection '{name}' is not found in the database. Collections: {string.Join(", ", collections.Select(x => x.Name))}.");
            }

            var context = CreateContext(userContext);

            context.CollIdentity.CollectionID = collection.CollectionID;

            var allDocIDs = GetDocIDs(
                context,
                collection);

            if (docID != null && !allDocIDs.Contains(docID.Value))
            {
                throw new ApiException($"Collection '{collection.Name}' does not have a document with ID {docID}.");
            }

            var docIDs = docID != null ?
                            new[] { docID.Value } :
                            allDocIDs.Skip(skip)
                                     .Take(take ?? DEFAULT_TAKE);

            return new JObject
            {
                ["collection"] = collection.Name,
                ["total"] = allDocIDs.Length,
                ["documents"] = new JArray(docIDs.Select(x => new JObject
                {
                    ["docID"] = x,
                    ["document"] = FormReader.ParseJson(collection.NativeDocumentStorage.ToJson(
                        context,
                        x))
                }))
            };
        }

        //context of the user has a filter and a page of the opened list, they must not hide documents here
        private static Context CreateContext(Context userContext)
        {
            var context = new Context(User.SystemUser)
            {
                LocalInstance = userContext.LocalInstance
            };

            context.SetCollIdentity(userContext.CollIdentity.Clone());

            return context;
        }

        //native storage is under all dimensions, so Security does not hide anything
        private static uint[] GetDocIDs(
            Context context,
            Collection collection)
        {
            return collection.NativeDocumentStorage
                             .GetDocIDs(context)
                             .OrderBy(x => x)
                             .ToArray();
        }
    }
}
