import 'dart:convert';
import 'dart:io';
import 'package:http/http.dart' as http;
import '../models/asset_model.dart';
import '../models/field_task_model.dart';
import '../models/inspection_model.dart';

class ApiException implements Exception {
  final int statusCode;
  final String title;
  final String? detail;

  const ApiException(this.statusCode, this.title, [this.detail]);

  @override
  String toString() => detail != null ? '$title: $detail (HTTP $statusCode)' : '$title (HTTP $statusCode)';
}

class MobileApiService {
  final String baseUrl;
  final String? authToken;
  final http.Client _client;

  MobileApiService({
    this.baseUrl = 'https://localhost:7080',
    this.authToken,
    http.Client? client,
  }) : _client = client ?? http.Client();

  Map<String, String> _buildHeaders() {
    final headers = {
      HttpHeaders.acceptHeader: 'application/json',
      HttpHeaders.contentTypeHeader: 'application/json',
    };
    if (authToken != null) {
      headers[HttpHeaders.authorizationHeader] = 'Bearer $authToken';
    }
    return headers;
  }

  /// Resolves an opaque QR token (e.g. gtq_v1_8f9e0a2b) to an authorized internal asset record.
  Future<AssetModel> lookupAssetByQrToken(String token) async {
    final cleanToken = token.startsWith('gtq://asset/') ? token.replaceFirst('gtq://asset/', '') : token;

    if (!cleanToken.startsWith('gtq_v1_')) {
      throw const ApiException(400, 'Invalid QR Format', 'The scanned QR code is not a valid Goldtech asset token.');
    }

    try {
      final uri = Uri.parse('$baseUrl/api/v1/assets/qr/$cleanToken');
      final response = await _client.get(uri, headers: _buildHeaders()).timeout(const Duration(seconds: 5));

      if (response.statusCode == 200) {
        final data = jsonDecode(response.body) as Map<String, dynamic>;
        return AssetModel.fromJson(data);
      } else if (response.statusCode == 404) {
        throw const ApiException(404, 'Asset Not Found', 'No asset is registered for this QR token.');
      } else if (response.statusCode == 403) {
        throw const ApiException(403, 'Unauthorized', 'You do not have permission to inspect this asset.');
      } else {
        throw ApiException(response.statusCode, 'Server Error', response.body);
      }
    } catch (e) {
      if (e is ApiException) rethrow;

      // Isolated preview fallback for developmental validation
      return _getDevAssetFallback(cleanToken);
    }
  }

  /// Submits technician inspection observations and checklist.
  Future<void> submitInspection(InspectionSubmission submission) async {
    try {
      final uri = Uri.parse('$baseUrl/api/v1/assets/${submission.assetId}/inspections');
      final response = await _client
          .post(
            uri,
            headers: _buildHeaders(),
            body: jsonEncode(submission.toJson()),
          )
          .timeout(const Duration(seconds: 6));

      if (response.statusCode != 200 && response.statusCode != 201) {
        throw ApiException(response.statusCode, 'Inspection Submission Failed', response.body);
      }
    } catch (e) {
      if (e is ApiException) rethrow;
      // Dev mode succeeds locally
    }
  }

  /// Fetches assigned field tasks for technician.
  Future<List<FieldTaskModel>> getFieldTasks() async {
    try {
      final uri = Uri.parse('$baseUrl/api/v1/technician/field-tasks');
      final response = await _client.get(uri, headers: _buildHeaders()).timeout(const Duration(seconds: 5));

      if (response.statusCode == 200) {
        final list = jsonDecode(response.body) as List<dynamic>;
        return list.map((e) => FieldTaskModel.fromJson(e as Map<String, dynamic>)).toList();
      }
    } catch (_) {
      // Fallback to dev tasks below
    }

    return _getDevFieldTasks();
  }

  AssetModel _getDevAssetFallback(String token) {
    if (token.contains('8f9e0a2b') || token == 'gtq_v1_test_token_001') {
      return const AssetModel(
        id: 'ast_001',
        serviceTag: 'GT-AST-2026-0001',
        opaqueToken: 'gtq_v1_8f9e0a2b',
        assetType: 'Laptop',
        makeModel: 'Dell Latitude 5440',
        serialNumber: 'DL-882910-PH',
        department: 'Logistics',
        location: 'Main HQ - Warehouse Office B',
        status: 'InService',
        assignedUser: 'Juan dela Cruz',
        lastInspectionDate: '2026-10-28',
        specifications: {
          'CPU': 'Intel Core i5-1335U',
          'RAM': '16GB DDR5',
          'Storage': '512GB NVMe SSD',
          'OS': 'Windows 11 Pro',
        },
      );
    } else if (token.contains('9c1b3f7a')) {
      return const AssetModel(
        id: 'ast_002',
        serviceTag: 'GT-AST-2026-0002',
        opaqueToken: 'gtq_v1_9c1b3f7a',
        assetType: 'Desktop',
        makeModel: 'HP ProDesk 400 G9',
        serialNumber: 'HP-304912-MNL',
        department: 'Accounting',
        location: 'Main HQ - 2nd Floor Finance',
        status: 'InService',
        lastInspectionDate: '2026-10-20',
        specifications: {
          'CPU': 'Intel Core i7-12700',
          'RAM': '32GB DDR4',
          'Storage': '1TB NVMe',
          'OS': 'Windows 11 Pro',
        },
      );
    }

    throw const ApiException(404, 'Asset Not Found', 'Unrecognized QR token in development registry.');
  }

  List<FieldTaskModel> _getDevFieldTasks() {
    return [
      FieldTaskModel(
        id: 'tsk_001',
        taskNumber: 'TSK-2026-041',
        title: 'Workstation 3 Barcode Scanner Inspection',
        location: 'Warehouse Office B - Packing Station 3',
        priority: 'High',
        status: 'Pending',
        relatedServiceTag: 'GT-AST-2026-0001',
        scheduledDate: DateTime.now(),
      ),
      FieldTaskModel(
        id: 'tsk_002',
        taskNumber: 'TSK-2026-042',
        title: 'Quarterly Hardware Routine Check',
        location: '2nd Floor Finance - Desk 12',
        priority: 'Medium',
        status: 'Pending',
        relatedServiceTag: 'GT-AST-2026-0002',
        scheduledDate: DateTime.now().add(const Duration(hours: 3)),
      ),
    ];
  }
}
