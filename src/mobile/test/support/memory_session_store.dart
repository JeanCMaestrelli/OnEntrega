import 'package:onentrega_driver/data/session_store.dart';

class MemorySessionStore implements SessionStore {
  SavedLogin? saved;
  Future<void> Function()? beforeWrite;
  bool failDelete = false;
  int deletes = 0;
  @override
  Future<SavedLogin?> read() async => saved;
  @override
  Future<void> write(SavedLogin login) async {
    await beforeWrite?.call();
    saved = login;
  }

  @override
  Future<void> delete() async {
    deletes++;
    if (failDelete) throw StateError('Storage unavailable');
    saved = null;
  }
}
