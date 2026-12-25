// Show-Locked-Users.js
//
// Lists every login that cannot sign in now, and why: locked after wrong passwords, or deactivated by an admin.
// Only reads; it changes nothing.
//
// How to use it: paste this whole file into the shell inside MongoDB Compass and press Enter.
//
// The database is ListingDB, the app's default (AppSettings:MongoDbDatabaseName). Change it below if yours differs.

function showLockedUsers() {
  var list = db.getSiblingDB("ListingDB").getCollection("Users")
    .find({ LockoutEnd: { $ne: null } }, { UserName: 1, Email: 1, LockoutEnd: 1 }).toArray();
  return list.map(function (u) {
    // The app stores the end of the lock as [.NET ticks, offset]
    var end = Array.isArray(u.LockoutEnd) ? new Date((Number(u.LockoutEnd[0]) - 621355968000000000) / 10000) : u.LockoutEnd;
    return { id: u._id, userName: u.UserName, email: u.Email, end: end };
  }).filter(function (u) { return u.end > new Date(); }).map(function (u) {
    var deactivated = u.end.getFullYear() > 2070;
    return { id: u.id, userName: u.userName, email: u.email,
      status: deactivated ? "deactivated by an admin" : "locked until " + u.end };
  });
}

showLockedUsers()
