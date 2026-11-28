// Тесты работают с базой напрямую настоящей командой: в AL.Data есть одноимённая обёртка со счётом запросов
// (CountedCommand.cs), и без псевдонима имя было бы неоднозначным там, где подключены оба пространства имён.
global using OleDbCommand = System.Data.OleDb.OleDbCommand;

// То же у соединения: в AL.Data – обёртка с общим соединением области чтения (ScopedConnection.cs, 10.10.2026).
global using OleDbConnection = System.Data.OleDb.OleDbConnection;
