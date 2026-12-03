// Assign-TeamFeed-To-Properties.js
//
// The Team Feed is now per property. Every post (Posts collection) belongs to ONE property, its PropertyId, and is
// only shown there; every group (Groups collection) belongs to ONE property too. Posts and groups made before this
// change have no PropertyId, so the app shows them nowhere until this script gives them one:
//
//   - A group without a property gets GROUP_PROPERTY_ID (old groups had no property, so there is nothing to guess
//     from; without GROUP_PROPERTY_ID they are only listed). The same team at another property must be created there.
//   - A post for a group gets that group's property (once the group has one).
//   - A post for everyone whose author had access to exactly ONE property when posting (PosterPropertyIds) gets that
//     property.
//   - Any other post (its author had 2+ properties, or none) is only listed, unless POST_PROPERTY_ID is set: then it
//     goes to that property. Leaving them out is the safe choice: guessing could show a post to the wrong hotel.
//
// By default it only REPORTS what it would do. Nothing changes until you set APPLY = true.
//
// The app's database is AppSettings:MongoDbDatabaseName, by default ListingDB.
//
// Usage, the shell inside MongoDB Compass:
//   use ListingDB
//   then paste this whole file and press Enter                        (report only)
//   var GROUP_PROPERTY_ID = 1           // optional: the property old groups go to
//   var POST_PROPERTY_ID = 1            // optional: the property posts that can't be placed go to
//   var APPLY = true
//   then paste this whole file again and press Enter                  (makes the changes)
//
// Usage, mongosh in a terminal:
//   mongosh "<connection string>" ListingDB Assign-TeamFeed-To-Properties.js
//   mongosh "<connection string>" --eval "var APPLY=true; var GROUP_PROPERTY_ID=1" ListingDB Assign-TeamFeed-To-Properties.js
//
// Everything runs inside one function, so pasting it again in the same shell is fine. Safe to run more than once:
// posts and groups that already have a property are left alone. Group members are not set here: add them in Group Master.

(function () {
  const apply = typeof APPLY !== "undefined" && APPLY === true;
  const groupProperty = typeof GROUP_PROPERTY_ID === "undefined" ? null : GROUP_PROPERTY_ID;
  const postProperty = typeof POST_PROPERTY_ID === "undefined" ? null : POST_PROPERTY_ID;
  print(`Database: ${db.getName()}  ${apply ? "(APPLY: making changes)" : "(REPORT ONLY: nothing is changed; set  var APPLY = true  to apply)"}`);

  const posts = db.getCollection("Posts");
  const groups = db.getCollection("Groups");
  const noProperty = { $or: [{ PropertyId: { $exists: false } }, { PropertyId: { $in: [null, 0] } }] };

  // ---- Groups ----
  const groupProperties = {};
  groups.find({ PropertyId: { $gt: 0 } }).forEach(g => (groupProperties[g._id] = g.PropertyId));

  const oldGroups = groups.find(noProperty).toArray();
  print(`\nGroups without a property: ${oldGroups.length}`);
  oldGroups.forEach(g => {
    if (groupProperty) {
      print(`  group ${g._id} "${g.Name}" -> property ${groupProperty}`);
      groupProperties[g._id] = groupProperty;
      if (apply) groups.updateOne({ _id: g._id }, { $set: { PropertyId: groupProperty, MemberUserIds: g.MemberUserIds || [] } });
    } else {
      print(`  group ${g._id} "${g.Name}" (not changed: set GROUP_PROPERTY_ID)`);
    }
  });

  // ---- Posts ----
  const oldPosts = posts.find(noProperty).toArray();
  print(`\nPosts without a property: ${oldPosts.length}`);
  let placed = 0;
  const unplaced = [];
  oldPosts.forEach(p => {
    let target = null;
    let why = "";
    if (p.TargetGroupId != null) {
      target = groupProperties[p.TargetGroupId] || null;
      why = `its group ${p.TargetGroupId}`;
    } else {
      const ids = [...new Set(p.PosterPropertyIds || [])];
      if (ids.length === 1) {
        target = ids[0];
        why = "the author's only property";
      }
    }
    if (!target && postProperty) {
      target = postProperty;
      why = "POST_PROPERTY_ID";
    }

    if (target) {
      placed++;
      print(`  post ${p._id} by ${p.AuthorName} -> property ${target} (${why})`);
      if (apply) posts.updateOne({ _id: p._id }, { $set: { PropertyId: target } });
    } else {
      unplaced.push(p);
    }
  });

  if (unplaced.length) {
    print(`\nPosts that can't be placed (not changed; set POST_PROPERTY_ID to send them to one property): ${unplaced.length}`);
    unplaced.forEach(p => print(`  post ${p._id} by ${p.AuthorName}, ${p.CreatedAt}: properties [${(p.PosterPropertyIds || []).join(", ")}]${p.TargetGroupId != null ? `, group ${p.TargetGroupId}` : ""}`));
  }

  print(`\n${apply ? "Done" : "Would change"}: ${placed} post(s), ${groupProperty ? oldGroups.length : 0} group(s).`);
})();
