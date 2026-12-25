using MongoDB.Bson;
using MongoDBBackend;
using PropertyMaster.Application.Common.Dependencies.DataAccess;
using PropertyMaster.Application.Common.MenuPermissions;
using System.Data;

namespace PropertyMaster.Application.Common.Menus.MenuQueries
{
    internal class GetMenuListQueryByUserId : INamedQuery
    {
        private readonly int _userId;
        private readonly DateTime? _asOfUtc;
        private readonly string _filterString;

        public GetMenuListQueryByUserId(int userId, DateTime? asOfUtc)
        {
            _userId = userId;
            _asOfUtc = asOfUtc;
        }

        public BsonArray? BsonPipeline => string.IsNullOrEmpty(_filterString) ? GetMenuItemsPipeline(_userId)
        : null;

        private BsonArray GetMenuItemsPipeline(int userId)
        {
            return new BsonArray
    {
        // 1. Match the user's permissions that count today (MenuPermissionRule), excluding hidden
        new BsonDocument(MongoStages.MATCH, new BsonDocument
        {
            { "UserId", userId },  // ✅ Changed to PascalCase to match MongoDB document
            { "AccessLevel", new BsonDocument("$ne", "hidden") }  // ✅ Changed to PascalCase
        }.Merge(MenuPermissionRule.Match(_asOfUtc))),

        // 2. Join with Menus collection
        new BsonDocument(MongoStages.LOOKUP, new BsonDocument
        {
            { "from", "Menus" },
            { "localField", "MenuID" },  // ✅ Changed to match your MongoDB field
            { "foreignField", "_id" },
            { "as", "menu" }
        }),

        // 3. Flatten the menu array
        new BsonDocument(MongoStages.UNWIND, "$menu"),

        // 4. Merge menu fields into root, prioritizing menu fields over original permission fields
        // This ensures 'label', 'path', 'order', 'hasDropdown', 'subItems', 'isVisible'
        // from the 'menu' document take precedence.
        new BsonDocument(MongoStages.REPLACEROOT, new BsonDocument
        {
            { "newRoot", new BsonDocument(MongoStages.MERGEOBJECTS, new BsonArray { "$$ROOT", "$menu" }) }
        }),

        // 5. Explicitly project desired fields, ensuring subItems is included.
        // This makes the output schema clear and guarantees subItems' presence.
        new BsonDocument(MongoStages.PROJECT, new BsonDocument
        {
            { "_id", "$_id" }, // The _id from the original permission document
            { "userId", "$UserId" },  // ✅ Map MongoDB PascalCase to DTO camelCase
            { "isActive", "$IsActive" },  // ✅ Map MongoDB PascalCase to DTO camelCase
            { "accessLevel", "$AccessLevel" },  // ✅ Map MongoDB PascalCase to DTO camelCase
            { "MenuID", "$MenuID" }, // Same name as the DTO property, so it is filled in (MenuNesting matches on it)
            { "parentMenuId", "$parentMenuId" }, // From the menu document: show this menu inside its parent's dropdown

            // Fields from the 'menu' document (now at the root level, prioritized by mergeObjects)
            { "label", "$label" },
            { "path", "$path" },
            { "order", new BsonDocument("$ifNull", new BsonArray { "$Priority", "$order", 0 }) }, // Use Priority if exists, fallback to order, then 0
            { "hasDropdown", "$hasDropdown" },
            { "subItems", "$subItems" }, // Explicitly include subItems
            { "isVisible", "$isVisible" },
            { "menuCreatedAt", "$createdAt" }, // Renamed to avoid conflict if original doc also has createdAt
            { "menuUpdatedAt", "$updatedAt" }  // Renamed to avoid conflict if original doc also has updatedAt
        }),

        // 6. Filter only visible menus (using the isVisible from the menu document)
        new BsonDocument(MongoStages.MATCH, new BsonDocument("isVisible", true)),

        // 6b. Label and order of the parent menu (if any), so a child can be grouped under its parent
        //     even when the user has no permission on the parent itself (see MenuNesting)
        new BsonDocument(MongoStages.LOOKUP, new BsonDocument
        {
            { "from", "Menus" },
            { "localField", "parentMenuId" },
            { "foreignField", "_id" },
            { "as", "parentMenu" }
        }),
        new BsonDocument(MongoStages.ADDFIELDS, new BsonDocument
        {
            { "parentLabel", new BsonDocument("$arrayElemAt", new BsonArray { "$parentMenu.label", 0 }) },
            { "parentOrder", new BsonDocument("$ifNull", new BsonArray
                {
                    new BsonDocument("$arrayElemAt", new BsonArray { "$parentMenu.Priority", 0 }),
                    new BsonDocument("$arrayElemAt", new BsonArray { "$parentMenu.order", 0 })
                })
            }
        }),
        new BsonDocument(MongoStages.PROJECT, new BsonDocument("parentMenu", 0)),

        // 7. Lookup Property documents whose AccessList contains this userId
        //    and that are Active.
        new BsonDocument(MongoStages.LOOKUP, new BsonDocument
        {
            { "from", "Property" },
            { "let", new BsonDocument("uid", "$userId") },
            { "pipeline", new BsonArray
                {
                    new BsonDocument(MongoStages.MATCH,
                        new BsonDocument("$expr",
                            new BsonDocument("$in",
                                new BsonArray { 
                                    "$$uid", 
                                    new BsonDocument("$ifNull", new BsonArray { "$AccessList", new BsonArray() })
                                }
                            )
                        )
                    ),
                    new BsonDocument(MongoStages.MATCH, new BsonDocument("Active", true)),
                    new BsonDocument(MongoStages.PROJECT, new BsonDocument
                    {
                        { "_id", 1 },
                        { "Name", 1 },
                        { "CompanyLogoURL", 1 },
                        { "AccessList", 1 },
                        { "Active", 1 }
                    })
                }
            },
            { "as", "property" }
        }),

        // 9. Convert property array to a single object (or null).
        new BsonDocument(MongoStages.ADDFIELDS, new BsonDocument
        {
            { "property", new BsonDocument("$arrayElemAt", new BsonArray { "$property", 0 }) }
        }),

        // 10. Sort by order (using the order from the menu document)
        new BsonDocument(MongoStages.SORT, new BsonDocument("order", 1)),

        
    };
        }


        public string QueryStr =>
        $"[{{ $match: {{ }} }}]";

        public CommandType CommandType => CommandType.Text;

        public IReadOnlyList<Common.Dependencies.DataAccess.NamedQueryParameter> Parameters => null;
    }
}

//db.getCollection("MenuPermissions").aggregate([
//  {
//    "$match": {
//        "userId": 1,
//      "isActive": true,
//      "accessLevel": { "$ne": "hidden" }
//    }
//},

//  {
//    "$lookup": {
//        "from": "Menus",
//      "localField": "menuId",
//      "foreignField": "_id",
//      "as": "menu"
//    }
//},

//  { "$unwind": "$menu" },

//  {
//    "$replaceRoot": {
//        "newRoot": { "$mergeObjects": ["$$ROOT", "$menu"] }
//    }
//},

//  {
//    "$project": {
//        "_id": "$_id",
//      "userId": "$userId",
//      "isActive": "$isActive",
//      "accessLevel": "$accessLevel",
//      "menuId": "$menuId",
//      "label": "$label",
//      "path": "$path",
//      "order": "$order",
//      "hasDropdown": "$hasDropdown",
//      "subItems": "$subItems",
//      "isVisible": "$isVisible",
//      "menuCreatedAt": "$createdAt",
//      "menuUpdatedAt": "$updatedAt"
//    }
//},

//  { "$match": { "isVisible": true } },

//  // Lookup Property documents whose AccessList contains the current userId
//  {
//    "$lookup": {
//        "from": "Property",
//      "let": { "uid": "$userId" },
//      "pipeline": [
//        { "$match": { "$expr": { "$in": ["$$uid", "$AccessList"] } } },
//        { "$match": { "Active": true } }, 
//        { "$project": { "_id": 1, "Name": 1, "CompanyLogoURL": 1, "AccessList": 1, "Active": 1 } }
//      ],
//      "as": "property"
//    }
//},

//  // Convert the property array to a single object (first match) or null
//  { "$addFields": { "property": { "$arrayElemAt": ["$property", 0] } } },

//  { "$sort": { "order": 1 } }
//])