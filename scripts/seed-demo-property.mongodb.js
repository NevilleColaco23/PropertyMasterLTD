// ============================================
// Demo Property Seeding Script
// ============================================
// Run this script in MongoDB Compass or mongo shell
// Database: ListingDB (or your database name)
// ============================================
// Creates the guest demo property (_id -1) and its rooms.
// A property's rooms are stored ONLY in the Room collection (Room.PropertyId = Property._id),
// never as an array on the Property document.
// Collection names: "Property" and "Room" (singular).
// The app also creates both automatically on the first guest login (UserService.EnsureGuestUserAsync).
// ============================================

use('ListingDB'); // Change to your database name if different

const DEMO_PROPERTY_ID = -1;

// ============================================
// 1. CREATE DEMO PROPERTY
// ============================================
print('\n📝 Step 1: Creating Demo Property...');

const existingProperty = db.Property.findOne({ _id: DEMO_PROPERTY_ID });

if (existingProperty) {
  print('⚠️  Demo property already exists. Skipping creation.');
  print(`   Current demo property: ${existingProperty.Name}`);
} else {
  db.Property.insertOne({
    "_id": DEMO_PROPERTY_ID,
    "Name": "The Grand Hotel - Demo",
    "Active": true,
    "PropertyCode": "DEMO0001",
    "CompanyLogoURL": "https://placehold.co/200x200/4CAF50/white?text=DEMO",
    "AccessList": [],  // Empty - will be populated as users are granted access
    "IsDemo": true,
    "IsDeleted": false,
    "CreatedAt": new Date(),
    "CreatedBy": 0
  });
  print('✅ Demo property created.');
}

// ============================================
// 2. CREATE DEMO ROOMS (Room collection)
// ============================================
print('\n📝 Step 2: Creating Demo Rooms...');

const demoRooms = [
  { RoomCode: "R101", RoomName: "Standard Single" },
  { RoomCode: "R102", RoomName: "Standard Double" },
  { RoomCode: "R201", RoomName: "Deluxe King" },
  { RoomCode: "R202", RoomName: "Deluxe Twin" },
  { RoomCode: "R301", RoomName: "Junior Suite" },
  { RoomCode: "R401", RoomName: "Presidential Suite" },
];

if (db.Room.findOne({ PropertyId: DEMO_PROPERTY_ID, IsDeleted: { $ne: true } })) {
  print('⚠️  Demo property already has rooms in the Room collection. Skipping.');
} else {
  // Negative ids, like the demo property and demo bookings, below any id already used
  const lowest = db.Room.find({ _id: { $type: "int" } }, { _id: 1 }).sort({ _id: 1 }).limit(1).toArray();
  let nextId = Math.min(lowest.length ? lowest[0]._id : 0, 0) - 1;

  demoRooms.forEach((r) => {
    db.Room.insertOne({
      "_id": NumberInt(nextId--),
      "PropertyId": NumberInt(DEMO_PROPERTY_ID),
      "RoomCode": r.RoomCode,
      "RoomName": r.RoomName,
      "Active": true,
      "CompanyLogoURL": "",
      "IsDemo": true,
      "IsDeleted": false,
      "CreatedAt": new Date(),
      "CreatedBy": NumberInt(0)
    });
  });
  print(`✅ Created ${demoRooms.length} demo rooms in the Room collection.`);
}

// ============================================
// 3. VERIFICATION
// ============================================
print('\n\n========================================');
print('✨ VERIFICATION SUMMARY');
print('========================================');

const demoProperty = db.Property.findOne({ _id: DEMO_PROPERTY_ID });
if (demoProperty) {
  const rooms = db.Room.find({ PropertyId: DEMO_PROPERTY_ID, IsDeleted: { $ne: true } }).sort({ RoomCode: 1 }).toArray();
  print(`✅ Demo Property: "${demoProperty.Name}" (ID: ${demoProperty._id})`);
  print(`   - Rooms (Room collection): ${rooms.length}`);
  print(`   - Property Code: ${demoProperty.PropertyCode}`);
  print(`   - Active: ${demoProperty.Active}`);
  print(`   - Logo URL: ${demoProperty.CompanyLogoURL}`);

  print('\n   📌 Rooms:');
  rooms.forEach((room, index) => {
    print(`      ${index + 1}. ${room.RoomCode} - ${room.RoomName} (${room.Active ? 'Active' : 'Inactive'})`);
  });
} else {
  print('❌ Demo Property: NOT FOUND');
}

print('\n========================================');
print('✅ Script Execution Complete!');
print('========================================\n');
