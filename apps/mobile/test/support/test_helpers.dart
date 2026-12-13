import 'package:goldtech_field/services/api_service.dart';

class MemorySessionStorage implements SessionStorage {
  String? token;
  String? username;
  int clearCalls = 0;
  int writeCalls = 0;
  bool throwOnRead = false;
  bool throwOnWrite = false;
  bool throwOnClear = false;

  MemorySessionStorage({this.token, this.username});

  @override
  Future<({String? token, String? username})> readSession() async {
    if (throwOnRead) {
      throw StateError('Simulated keystore error');
    }
    return (token: token, username: username);
  }

  @override
  Future<void> writeSession({required String token, String? username}) async {
    writeCalls++;
    if (throwOnWrite) {
      throw StateError('Simulated keystore write error');
    }
    this.token = token;
    this.username = username;
  }

  @override
  Future<void> clearSession() async {
    clearCalls++;
    if (throwOnClear) {
      throw StateError('Simulated keystore delete error');
    }
    token = null;
    username = null;
  }
}

class MemoryLogoutTombstoneStore implements LogoutTombstoneStore {
  String? hash;
  int writeCalls = 0;
  int clearCalls = 0;

  @override
  Future<String?> readTombstoneHash() async => hash;

  @override
  Future<void> writeTombstoneHash(String tokenHash) async {
    writeCalls++;
    hash = tokenHash;
  }

  @override
  Future<void> clearTombstone() async {
    clearCalls++;
    hash = null;
  }
}

typedef TestSessionStorage = MemorySessionStorage;

// Assembled at runtime so secret scanners do not flag a synthetic 64-hex test fixture as a live API key.
final String validHexToken = List.filled(4, '0123456789abcdef').join();
const String sampleAssetId = '11111111-2222-3333-4444-555555555555';

Map<String, dynamic> fullAssetJson({
  String id = sampleAssetId,
  String serviceTag = 'GT-IT-0027',
  String? description = 'Dell Latitude 5440',
  String? specifications = 'Intel Core i5-1335U, 16GB RAM',
  String? condition = 'Good',
  String? location = 'Main HQ - Warehouse Office B',
  String? custodianId = 'aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee',
  String? technicianId = 'ffffffff-1111-2222-3333-444444444444',
  dynamic version = 3,
  String createdAt = '2026-11-01T08:00:00Z',
  String? qrToken,
}) {
  return {
    'id': id,
    'serviceTag': serviceTag,
    'description': ?description,
    'specifications': ?specifications,
    'condition': ?condition,
    'location': ?location,
    'custodianId': custodianId,
    'technicianId': technicianId,
    'version': version,
    'createdAt': createdAt,
    'qrToken': qrToken,
  };
}

Map<String, dynamic> widgetAssetJson({int version = 2}) => fullAssetJson(
      description: 'Workstation 3 Barcode Scanner',
      specifications: 'USB-C 2D Imager',
      location: 'Warehouse Office B - Packing Station 3',
      custodianId: null,
      version: version,
      createdAt: '2026-11-05T08:00:00Z',
    );
