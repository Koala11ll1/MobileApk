using System.Text.Json.Serialization;
using ZarobitokApp.Models;

namespace ZarobitokApp.Services;

/// <summary>
/// JSON без рефлексії: код читання й запису генерується під час компіляції. Старт швидший, а тример
/// (TrimMode=full) бачить, які поля потрібні. Новий тип у сховищі треба дописати сюди — інакше не збереться.
/// </summary>
[JsonSerializable(typeof(ShiftState))]
[JsonSerializable(typeof(List<ShiftLogEntry>))]
[JsonSerializable(typeof(List<ExtraItem>))]
[JsonSerializable(typeof(List<ExtraTick>))]
[JsonSerializable(typeof(List<SideJob>))]
[JsonSerializable(typeof(List<CrashEntry>))]
internal sealed partial class StoreJson : JsonSerializerContext;

/// <summary>Резервна копія — той самий JSON, але з відступами: файл можна відкрити й прочитати.</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(BackupData))]
internal sealed partial class BackupJson : JsonSerializerContext;
