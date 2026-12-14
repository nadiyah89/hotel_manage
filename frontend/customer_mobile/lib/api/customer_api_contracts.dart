/// Concrete customer resource routes/DTOs will be supplied by approved Phase 4
/// contracts. This boundary does not pretend existing staff APIs are customer APIs.
class CustomerReadContract<T> {
  const CustomerReadContract({required this.path, required this.decode});
  final String path;
  final T Function(Map<String, dynamic> json) decode;
}

/// Existing API error conventions: message envelopes and ProblemDetails fields.
class BackendProblem {
  const BackendProblem({this.message, this.title, this.status});
  factory BackendProblem.fromJson(Map<String, dynamic> json) => BackendProblem(
    message: json['message'] is String ? json['message'] as String : null,
    title: json['title'] is String ? json['title'] as String : null,
    status: json['status'] is int ? json['status'] as int : null,
  );
  final String? message, title;
  final int? status;
}

enum CustomerApiErrorKind {
  configuration,
  timeout,
  network,
  unauthorized,
  forbidden,
  notFound,
  validation,
  server,
  invalidResponse,
}

class CustomerApiException implements Exception {
  const CustomerApiException(this.kind, {this.statusCode});
  final CustomerApiErrorKind kind;
  final int? statusCode;
  @override
  String toString() => 'Customer API request failed (${kind.name}).';
}
