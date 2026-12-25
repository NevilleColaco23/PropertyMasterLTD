# Demo Property MongoDB Seeding Scripts

## 🎯 Overview

This folder contains MongoDB scripts to seed demo property data for new users.

**Two scripts:**
1. ✅ `seed-demo-property.mongodb.js` - Creates the demo property
2. ✅ `add-demo-access-to-user.mongodb.js` - Grants demo access to existing users

---

## 📁 Other Mongo Scripts (`scripts/mongo/`)

Older ad-hoc mongosh scripts that used to sit in the repo root. They are not part of the build, and many assume specific dates, property IDs or data, so read a script before running it.

| Folder | Purpose | Scripts |
|---|---|---|
| `mongo/queries/` | Everyday queries to use again, such as unlocking a user. Start with its [README](mongo/queries/README.md) | `Set-User-Password.js`, `Show-Locked-Users.js`, `Turn-Off-Two-Step-Login.js`, `Unlock-User.js` |
| `mongo/seed/` | Add menu items and permissions, widgets, sample bookings, rooms and guests, and backfill fields | `Add-GuestMaster-MenuItem.js`, `Add-Reports-MenuItems.js`, `Add-RoomsMaster-MenuItem.js`, `Add-Staff-MenuItems.js`, `Add-UserAccountMaster-MenuItem.js`, `Reorder-Nav-Menus.js`, `Seed-WidgetLibrary.js`, `Seed_RoomPlanner_TestBookings_And_Guests.js`, `seed-bookings-data.js`, `add-bookings-next-7-days.js`, `create-bookings-exact-date.js`, `Backfill-Booking-StatusId.js` |
| `mongo/fixes/` | One-off data repairs | `Assign-Guests-To-Properties.js`, `Assign-TeamFeed-To-Properties.js`, `Move-Property-Rooms-To-Room-Collection.js`, `Move-Staff-To-Departments-And-Positions.js`, `Sync-MenuPermissions-Counter.js` |
| `mongo/debug/` | Read-only queries and checks | `debug-bookings-kpi.js`, `test-bookings-today.js` |
| `mongo/db-backup/` | Back up the database to OneDrive and test a backup. See its [README](mongo/db-backup/README.md) | `Backup-Database.ps1`, `Restore-Database.ps1` |

For a new menu page, copy one of the `mongo/seed/Add-*-MenuItem.js` scripts (for example `Add-GuestMaster-MenuItem.js`).

---

## 🚀 Quick Setup

### Step 1: Create Demo Property

**Using MongoDB Compass:**

1. **Open MongoDB Compass**
2. **Connect** to your MongoDB instance
3. **Select** database: `ListingDB`
4. **Click** "Mongosh" tab (bottom of screen)
5. **Copy** entire contents of `seed-demo-property.mongodb.js`
6. **Paste** into Mongosh
7. **Press Enter**

**Expected Output:**
```
📝 Step 1: Creating Demo Property...
✅ Demo property created.

📝 Step 2: Creating Demo Rooms...
✅ Created 6 demo rooms in the Room collection.

========================================
✨ VERIFICATION SUMMARY
========================================
✅ Demo Property: "The Grand Hotel - Demo" (ID: -1)
   - Rooms (Room collection): 6
   - Property Code: DEMO0001
   - Active: true
```

---

### Step 2: Add Demo Access to Your User

**Edit the script first:**

1. Open `add-demo-access-to-user.mongodb.js`
2. **Line 13:** Change the email to yours:
```javascript
const userEmail = "your-email@example.com"; // 👈 CHANGE THIS
```

**Run the script:**

1. **Copy** entire contents of `add-demo-access-to-user.mongodb.js`
2. **Paste** into Mongosh
3. **Press Enter**

**Expected Output:**
```
✅ Demo property found: "The Grand Hotel - Demo"
✅ User found: YourUsername (ID: 18)
📝 Adding demo property access...
✅ Demo property access added successfully!

========================================
✨ VERIFICATION
========================================
User: YourUsername (your-email@example.com)
Properties Access: 1

📌 Property Access List:
   1. Property: The Grand Hotel - Demo (ID: -1) 🎪 DEMO
      - Active: true
      - From: 2024-03-15...
      - To: 2025-03-15...
```

---

## 📋 What Gets Created

### Demo Property Structure

Based on `classfiles/Domain/Property/Property.cs`. A property has **no rooms array**: its rooms are stored
only in the `Room` collection (see below).

```javascript
// Property collection
{
  "_id": -1,                    // Property.Id (int)
  "Name": "The Grand Hotel - Demo",  // Property.Name (string)
  "Active": true,               // Property.Active (bool)
  "PropertyCode": "DEMO0001",   // Property.PropertyCode (string)
  "CompanyLogoURL": "https://placehold.co/200x200/4CAF50/white?text=DEMO",
  "AccessList": [],             // Empty initially
  "IsDemo": true,               // Custom flag (not in domain model)
  "IsDeleted": false,
  "CreatedAt": ISODate("..."),
  "CreatedBy": 0
}
```

### 6 Demo Rooms

Based on `classfiles/Domain/Property/Room.cs`. Stored in the `Room` collection with `PropertyId: -1` and
negative ids (`-1`, `-2`, …, below any id already in the collection), so they never collide with ids the app
hands out from the `KeyCounter` "Room" sequence.

```javascript
// Room collection
{
  "_id": -1,                    // Room.Id (int)
  "PropertyId": -1,             // Room.PropertyId (int) = Property._id
  "RoomCode": "R101",           // Room.RoomCode (string)
  "RoomName": "Standard Single",  // Room.RoomName (string)
  "Active": true,               // Room.Active (bool)
  "CompanyLogoURL": "",         // Room.CompanyLogoURL (string)
  "IsDemo": true,
  "IsDeleted": false,
  "CreatedAt": ISODate("..."),
  "CreatedBy": 0
}
```

| Room Code | Room Name |
|-----------|-----------|
| R101 | Standard Single |
| R102 | Standard Double |
| R201 | Deluxe King |
| R202 | Deluxe Twin |
| R301 | Junior Suite |
| R401 | Presidential Suite |

These are the same rooms the app creates on the first guest login when the demo property has none.

---

## 🔍 Schema Comparison

Your existing property structure vs demo property:

### Your Existing Property (ID: 100)
```javascript
{
  "_id": 100,
  "Name": "The Grand Meredian",
  "Active": true,
  "PropertCode": "123AAAA",  // ⚠️ Typo: "PropertCode" instead of "PropertyCode"
  "CompanyLogoURL": "https://i.postimg.cc/W174BkHS/hotel.jpg",
  "AccessList": [1, 100]
}
// Its rooms: db.Room.find({ PropertyId: 100 })
```

### Demo Property (ID: -1)
```javascript
{
  "_id": -1,
  "Name": "The Grand Hotel - Demo",
  "Active": true,
  "PropertyCode": "DEMO0001",  // ✅ Correct spelling
  "CompanyLogoURL": "https://placehold.co/200x200/4CAF50/white?text=DEMO",
  "AccessList": [],
  "IsDemo": true
}
// Its rooms: db.Room.find({ PropertyId: -1 })
```

Neither property document has a rooms array. If an older property still has one, run
`scripts/mongo/fixes/Move-Property-Rooms-To-Room-Collection.js` (it copies any room that is only in the array
into the `Room` collection, then removes the array).

---

## 🔧 Troubleshooting

### Issue: "Demo property not created"

**Check:**
```javascript
db.Property.findOne({ _id: -1 })
db.Room.countDocuments({ PropertyId: -1, IsDeleted: { $ne: true } })   // should be 6
```

**If the property is null or it has no rooms, run:**
```javascript
// Run seed-demo-property.mongodb.js again: it creates whichever of the two is missing
```

---

### Issue: "User doesn't have demo access after signup"

**Check user's PropertyAccessList:**
```javascript
db.Users.findOne(
  { Email: "your-email@example.com" },
  { PropertyAccessList: 1, UserName: 1 }
)
```

**If PropertyAccessList is empty or missing demo (-1):**
- Run `add-demo-access-to-user.mongodb.js`

---

### Issue: "PropertyAccessList structure mismatch"

Your `PropertyAccessList` schema (from `Domain/Users/Users.cs`):
```javascript
{
  "Id": -1,          // int (Property ID reference)
  "IsActive": true,  // bool
  "From": ISODate("..."),      // DateTime
  "To": ISODate("..."),        // DateTime
  "CreatedDate": ISODate("..."), // DateTime
  "CreatedBy": 18    // int (User ID)
}
```

**Note:** Field is `Id` (not `PropertyID`)!

---

## 📊 Verify Everything Works

### 1. Check Demo Property and Its Rooms Exist
```javascript
db.Property.find({ _id: -1 })
db.Room.find({ PropertyId: -1 })   // rooms are stored here, not on the property
```

### 2. Check User Has Access
```javascript
db.Users.findOne(
  { Email: "your-email@example.com" },
  { UserName: 1, PropertyAccessList: 1 }
)

// Should show:
// {
//   "PropertyAccessList": [
//     { "Id": -1, "IsActive": true, ... }
//   ]
// }
```

### 3. Count Properties
```javascript
// Your properties (ID >= 0)
db.Property.countDocuments({ _id: { $gte: 0 } })

// Demo property (ID = -1)
db.Property.countDocuments({ _id: -1 })

// Total
db.Property.countDocuments()
```

---

## 🗑️ Cleanup Commands

### Remove Demo Property
```javascript
db.Property.deleteOne({ _id: -1 })
db.Room.deleteMany({ PropertyId: -1 })
print('✅ Demo property and its rooms deleted');
```

### Remove Demo Access from All Users
```javascript
db.Users.updateMany(
  {},
  { $pull: { PropertyAccessList: { Id: -1 } } }
)
print('✅ Demo access removed from all users');
```

### Complete Cleanup
```javascript
// Remove demo property and its rooms
db.Property.deleteOne({ _id: -1 })
db.Room.deleteMany({ PropertyId: -1 })

// Remove demo access from all users
db.Users.updateMany(
  {},
  { $pull: { PropertyAccessList: { Id: -1 } } }
)

print('✅ All demo data removed');
```

---

## 🎓 Understanding PropertyAccessList

### Your Domain Model
```csharp
// classfiles/Domain/Users/Users.cs
public class PropertyAccessList
{
    public int Id { get; set; }          // Property ID (references Property._id)
    public bool IsActive { get; set; }
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public DateTime CreatedDate { get; set; }
    public int CreatedBy { get; set; }   // User ID who granted access
}
```

### MongoDB Document
```javascript
{
  "_id": 18,
  "Email": "user@example.com",
  "PropertyAccessList": [
    {
      "Id": 100,           // Your real property
      "IsActive": true,
      "From": ISODate("..."),
      "To": ISODate("..."),
      "CreatedDate": ISODate("..."),
      "CreatedBy": 1
    },
    {
      "Id": -1,            // Demo property
      "IsActive": true,
      "From": ISODate("..."),
      "To": ISODate("..."),
      "CreatedDate": ISODate("..."),
      "CreatedBy": 18,
      "IsDemo": true       // Custom flag (not in domain model)
    }
  ]
}
```

---

## ⚠️ Important Notes

### Field Name: "Id" not "PropertyID"

Your domain model uses `Id`:
```csharp
public class PropertyAccessList
{
    public int Id { get; set; }  // ← Not "PropertyID"!
}
```

So MongoDB documents must use:
```javascript
{ "Id": -1 }  // ✅ Correct
// NOT:
{ "PropertyID": -1 }  // ❌ Wrong
```

### PropertyCode Typo

Your existing property has:
```javascript
"PropertCode": "123AAAA"  // ⚠️ Typo
```

But your domain model uses:
```csharp
public string PropertyCode { get; set; }  // ✅ Correct
```

**Recommendation:** Fix the typo in your existing property:
```javascript
db.Property.updateOne(
  { _id: 100 },
  {
    $set: { PropertyCode: "123AAAA" },
    $unset: { PropertCode: "" }
  }
)
```

---

## 📞 Support

If you encounter issues:

1. **Check logs**: Look at Serilog output in console
2. **Verify schema**: Run `seed-demo-property.mongodb.js` - it shows schema comparison
3. **Check DemoPropertyService**: Line 174 uses `"Id"` (not `"PropertyID"`)

---

**Created:** March 2024  
**Based on:** Your actual Property and PropertyAccessList domain models  
**Last Updated:** March 2024
