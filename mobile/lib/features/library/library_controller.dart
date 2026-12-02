import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/api/generated/api_client.dart';
import '../../core/cache/cached.dart';
import '../../core/errors/api_error.dart';
import '../../core/providers.dart';
import '../../core/realtime/documents_hub.dart';

enum LibraryFilter { all, favorites, failed }

class LibraryState {
  const LibraryState({
    this.search = '',
    this.filter = LibraryFilter.all,
    this.items = const [],
    this.total = 0,
    this.page = 0,
    this.loading = false,
    this.loadingMore = false,
    this.error,
    this.savedAt,
  });

  final String search;
  final LibraryFilter filter;
  final List<DocumentResponse> items;
  final int total;
  final int page;
  final bool loading;
  final bool loadingMore;
  final ApiError? error;

  /// Preenchido quando a lista veio do cache (sem conexão).
  final DateTime? savedAt;

  bool get hasMore => items.length < total && savedAt == null;

  LibraryState copyWith({
    String? search,
    LibraryFilter? filter,
    List<DocumentResponse>? items,
    int? total,
    int? page,
    bool? loading,
    bool? loadingMore,
    ApiError? error,
    bool clearError = false,
    DateTime? savedAt,
    bool clearSavedAt = false,
  }) => LibraryState(
    search: search ?? this.search,
    filter: filter ?? this.filter,
    items: items ?? this.items,
    total: total ?? this.total,
    page: page ?? this.page,
    loading: loading ?? this.loading,
    loadingMore: loadingMore ?? this.loadingMore,
    error: clearError ? null : (error ?? this.error),
    savedAt: clearSavedAt ? null : (savedAt ?? this.savedAt),
  );
}

final libraryProvider = NotifierProvider<LibraryController, LibraryState>(LibraryController.new);

/// Biblioteca: lista com busca, filtros e páginas de 30. Atualiza sozinha com os eventos do SignalR.
class LibraryController extends Notifier<LibraryState> {
  static const pageSize = 30;
  Timer? _debounce;

  @override
  LibraryState build() {
    ref.listen(hubEventsProvider, (_, next) {
      final event = next.value;
      if (event != null) _onHubEvent(event);
    });
    ref.onDispose(() => _debounce?.cancel());
    Future.microtask(load);
    return const LibraryState(loading: true);
  }

  String get _cacheKey => 'library:${state.filter.name}:${state.search}';

  Future<void> load() async {
    state = state.copyWith(loading: true, clearError: true);
    try {
      final result = await fetchCached(
        cache: ref.read(cacheProvider),
        key: _cacheKey,
        fetch: () => _fetch(1),
        toJson: (v) => v.toJson(),
        fromJson: (j) => DocumentResponsePagedResponse.fromJson(j! as Map<String, Object?>),
      );
      state = state.copyWith(
        items: result.value.items,
        total: result.value.totalCount,
        page: 1,
        loading: false,
        savedAt: result.savedAt,
        clearSavedAt: !result.fromCache,
      );
    } catch (e) {
      state = state.copyWith(loading: false, error: ApiError.from(e));
    }
  }

  Future<void> loadMore() async {
    if (!state.hasMore || state.loadingMore || state.loading) return;
    state = state.copyWith(loadingMore: true);
    try {
      final next = await _fetch(state.page + 1);
      state = state.copyWith(items: [...state.items, ...next.items], total: next.totalCount, page: state.page + 1, loadingMore: false);
    } catch (e) {
      state = state.copyWith(loadingMore: false, error: ApiError.from(e));
    }
  }

  Future<DocumentResponsePagedResponse> _fetch(int page) => ref
      .read(apiProvider)
      .documents
      .getApiV1Documents(
        search: state.search.isEmpty ? null : state.search,
        favorite: state.filter == LibraryFilter.favorites ? true : null,
        status: state.filter == LibraryFilter.failed ? DocumentStatus.failed : null,
        sort: DocumentSort.recent,
        page: page,
        pageSize: pageSize,
      );

  void setSearch(String value) {
    _debounce?.cancel();
    _debounce = Timer(const Duration(milliseconds: 350), () {
      state = state.copyWith(search: value.trim());
      load();
    });
  }

  void setFilter(LibraryFilter filter) {
    state = state.copyWith(filter: filter);
    load();
  }

  /// Troca um documento na lista (depois de favoritar, renomear, enviar...).
  void upsert(DocumentResponse doc) {
    final index = state.items.indexWhere((d) => d.id == doc.id);
    if (index < 0) {
      state = state.copyWith(items: [doc, ...state.items], total: state.total + 1);
    } else {
      state = state.copyWith(items: [...state.items]..[index] = doc);
    }
  }

  void remove(String id) => state = state.copyWith(items: state.items.where((d) => d.id != id).toList(), total: state.total - 1);

  Future<void> toggleFavorite(DocumentResponse doc) async {
    final updated = await ref
        .read(apiProvider)
        .documents
        .putApiV1DocumentsByIdFavorite(
          id: doc.id,
          body: FavoriteRequest(isFavorite: !doc.isFavorite),
        );
    upsert(updated);
  }

  void _onHubEvent(HubEvent event) {
    if (event.name == 'reconnected') {
      load();
      return;
    }

    if (event.name != 'documentProgress') return;
    final index = state.items.indexWhere((d) => d.id == event.documentId);
    if (index < 0) return;
    final status = event.data['status'] as String?;
    if (status == 'Ready' || status == 'Failed') {
      // Contagens completas (páginas sem texto etc.) vêm da API.
      ref.read(apiProvider).documents.getApiV1DocumentsById(id: event.documentId!).then(upsert, onError: (_) {});
      return;
    }

    final doc = state.items[index];
    upsert(
      DocumentResponse.fromJson({
        ...doc.toJson(),
        'status': status ?? doc.status,
        'stage': event.data['stage'] ?? doc.stage,
        'pagesProcessed': event.data['pagesProcessed'] ?? doc.pagesProcessed,
        'pageCount': event.data['pageCount'] ?? doc.pageCount,
        'progressPercent': event.data['progressPercent'] ?? doc.progressPercent,
      }),
    );
  }
}
