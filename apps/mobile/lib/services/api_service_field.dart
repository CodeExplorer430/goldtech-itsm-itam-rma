part of 'api_service.dart';

extension MobileApiServiceField on MobileApiService {
  /// Validates a 64-character hex QR token (optionally unwrapped from `gtq://asset/`)
  /// and resolves the asset through `GET /api/v1/assets/qr/{token}`.
  Future<AssetModel> lookupAssetByQrToken(String token) async {
    final trimmed = token.trim();
    final cleanToken = trimmed.startsWith('gtq://asset/')
        ? trimmed.substring('gtq://asset/'.length)
        : trimmed;

    if (!MobileApiService._qrTokenRegex.hasMatch(cleanToken)) {
      throw const ApiException(
        400,
        'Invalid QR Format',
        'The scanned QR code must be a 64-character hexadecimal asset token.',
        'invalid_qr',
      );
    }

    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/assets/qr/${Uri.encodeComponent(cleanToken)}');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 30),
      networkErrorMessage: 'Cannot connect to backend service',
    );

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'asset lookup');
      try {
        return AssetModel.fromJson(data);
      } catch (_) {
        throw const ApiException(
          500,
          'Malformed Response',
          'The server returned an invalid asset lookup payload.',
          'malformed_json',
        );
      }
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Asset Lookup Failed',
      fallbackCode: 'lookup_failed',
      requestEpoch: requestEpoch,
    );
  }

  /// Fetches a single technician-scoped asset record from `GET /api/v1/assets/{id}`.
  Future<AssetModel> getAssetById(String assetId) async {
    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/assets/${Uri.encodeComponent(assetId)}');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 30),
      networkErrorMessage: 'Cannot reach asset service',
    );

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'asset detail');
      try {
        return AssetModel.fromJson(data);
      } catch (_) {
        throw const ApiException(
          500,
          'Malformed Response',
          'The server returned an invalid asset detail payload.',
          'malformed_json',
        );
      }
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Asset Refresh Failed',
      fallbackCode: 'asset_refresh_failed',
      requestEpoch: requestEpoch,
    );
  }

  /// Fetches a cursor-paginated page of technician-scoped assigned assets from
  /// `GET /api/v1/assets?limit=25[&after=<cursor>]`, preserving `nextCursor`.
  Future<FieldTaskPage> getFieldTasksPage({String? after, int limit = 25}) async {
    final requestEpoch = _sessionEpoch;
    final queryParams = <String, String>{'limit': '$limit'};
    final trimmedAfter = after?.trim();
    if (trimmedAfter != null && trimmedAfter.isNotEmpty) {
      queryParams['after'] = trimmedAfter;
    }
    final uri = Uri.parse('$baseUrl/api/v1/assets').replace(queryParameters: queryParams);
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 30),
      networkErrorMessage: 'Cannot reach asset service',
    );

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'assets page');
      final items = data['items'];
      if (items is! List<dynamic>) {
        throw const ApiException(500, 'Malformed Response', 'AssetPage is missing items array.', 'malformed_json');
      }
      final rawNextCursor = data['nextCursor'];
      if (rawNextCursor != null && rawNextCursor is! String) {
        throw const ApiException(500, 'Malformed Response', 'AssetPage has invalid nextCursor.', 'malformed_json');
      }
      final nextCursor = (rawNextCursor is String && rawNextCursor.trim().isNotEmpty)
          ? rawNextCursor.trim()
          : null;
      try {
        final tasks = items
            .map((e) => FieldTaskModel.fromAsset(AssetModel.fromJson(e as Map<String, dynamic>)))
            .toList();
        return FieldTaskPage(items: tasks, nextCursor: nextCursor);
      } catch (_) {
        throw const ApiException(
          500,
          'Malformed Response',
          'The server returned an invalid asset list item.',
          'malformed_json',
        );
      }
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Asset Queue Error',
      fallbackCode: 'asset_list_error',
      requestEpoch: requestEpoch,
    );
  }

  /// Fetches technician-scoped assigned assets from `GET /api/v1/assets?limit=25`
  /// and maps persisted `AssetView` entries into field tasks.
  Future<List<FieldTaskModel>> getFieldTasks({String? after}) async {
    final page = await getFieldTasksPage(after: after);
    return page.items;
  }

  /// Fetches immutable physical inspection records from `GET /api/v1/assets/{id}/inspections?limit=25`.
  Future<List<AssetInspection>> getAssetInspections(String assetId) async {
    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/assets/${Uri.encodeComponent(assetId)}/inspections?limit=25');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 30),
      networkErrorMessage: 'Cannot load inspection history',
    );

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'inspections page');
      final items = data['items'];
      if (items is! List<dynamic>) {
        throw const ApiException(500, 'Malformed Response', 'InspectionPage is missing items array.', 'malformed_json');
      }
      try {
        return items.map((e) => AssetInspection.fromJson(e as Map<String, dynamic>)).toList();
      } catch (_) {
        throw const ApiException(
          500,
          'Malformed Response',
          'The server returned an invalid inspection history item.',
          'malformed_json',
        );
      }
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Inspection History Error',
      fallbackCode: 'inspections_error',
      requestEpoch: requestEpoch,
    );
  }

  /// Fetches immutable asset audit history from `GET /api/v1/assets/{id}/history?limit=25`.
  Future<List<AssetHistoryEntry>> getAssetHistory(String assetId) async {
    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/assets/${Uri.encodeComponent(assetId)}/history?limit=25');
    final response = await _send(
      () => _client.get(uri, headers: _buildHeaders()),
      timeout: const Duration(seconds: 30),
      networkErrorMessage: 'Cannot load asset history',
    );

    if (response.statusCode == 200) {
      final data = _decodeJsonObject(response, 'history page');
      final items = data['items'];
      if (items is! List<dynamic>) {
        throw const ApiException(500, 'Malformed Response', 'AssetHistoryPage is missing items array.', 'malformed_json');
      }
      try {
        return items.map((e) => AssetHistoryEntry.fromJson(e as Map<String, dynamic>)).toList();
      } catch (_) {
        throw const ApiException(
          500,
          'Malformed Response',
          'The server returned an invalid asset history item.',
          'malformed_json',
        );
      }
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Asset History Error',
      fallbackCode: 'history_error',
      requestEpoch: requestEpoch,
    );
  }

  /// Submits technician inspection observations via `POST /api/v1/assets/{id}/inspections`.
  /// Uses caller-supplied stable [idempotencyKey] across retries when provided.
  Future<AssetModel?> submitInspection(
    InspectionSubmission submission, {
    String? idempotencyKey,
  }) async {
    final requestEpoch = _sessionEpoch;
    final uri = Uri.parse('$baseUrl/api/v1/assets/${Uri.encodeComponent(submission.assetId)}/inspections');
    final trimmedKey = idempotencyKey?.trim();
    final effectiveKey = (trimmedKey != null && trimmedKey.isNotEmpty)
        ? (trimmedKey.length > 128 ? trimmedKey.substring(0, 128) : trimmedKey)
        : MobileApiService.generateIdempotencyKey(prefix: 'insp');

    final headers = _buildHeaders();
    headers['Idempotency-Key'] = effectiveKey;
    headers['If-Match'] = '"${submission.version}"';

    final response = await _send(
      () => _client.post(
        uri,
        headers: headers,
        body: jsonEncode(submission.toApiJson()),
      ),
      timeout: const Duration(seconds: 30),
      networkErrorMessage: 'Cannot submit inspection',
    );

    if (response.statusCode == 200 || response.statusCode == 201) {
      if (response.body.trim().isEmpty) return null;
      try {
        final decoded = jsonDecode(response.body);
        if (decoded is Map<String, dynamic> && decoded.containsKey('id') && decoded.containsKey('serviceTag')) {
          return AssetModel.fromJson(decoded);
        }
      } catch (_) {
        // Non-AssetView 200/201 body is still treated as accepted if HTTP succeeded.
      }
      return null;
    }

    throw await _buildProblemException(
      response,
      fallbackTitle: 'Inspection Submission Failed',
      fallbackCode: 'submission_failed',
      requestEpoch: requestEpoch,
    );
  }
}
