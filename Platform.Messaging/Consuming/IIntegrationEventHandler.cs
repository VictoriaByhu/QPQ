using Platform.Messaging.Events;

namespace Platform.Messaging.Consuming;

/// <summary>Результат обробки: від нього залежать лише метрики й лог — у будь-якому з цих випадків повідомлення підтверджується.</summary>
public enum HandleOutcome
{
    /// <summary>Зміну застосовано.</summary>
    Applied,

    /// <summary>EventId уже оброблено раніше (повторна доставка) — стан не змінено.</summary>
    Duplicate,

    /// <summary>Подія застаріла (прийшла після новішої зміни того самого запису) — стан не змінено.</summary>
    Stale
}

/// <summary>
/// Обробник одного типу події. Реєструється як scoped (залежності — репозиторії, кеш — живуть у межах
/// повідомлення). Обробник ІДЕМПОТЕНТНИЙ: повторна обробка тієї самої події не змінює стан удруге.
/// Тимчасовий збій — просто виняток (повідомлення повториться); постійний — PermanentFailureException (одразу в DLQ).
/// </summary>
public interface IIntegrationEventHandler<in TEvent> where TEvent : IntegrationEvent
{
    Task<HandleOutcome> HandleAsync(TEvent @event, CancellationToken ct);
}

/// <summary>Постійний збій: повтор не допоможе (некоректні дані, невідомий тип події), повідомлення йде в DLQ без повторів.</summary>
public sealed class PermanentFailureException(string message, Exception? inner = null) : Exception(message, inner);
