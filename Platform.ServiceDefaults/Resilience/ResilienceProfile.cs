namespace Platform.ServiceDefaults.Resilience;

/// <summary>
/// Набір параметрів Standard Resilience Handler для одного клієнта. Профіль відображає критичність сервісу:
/// чим важливіший сервіс, тим більше повторів і чутливіший circuit breaker; чим менш важливий — тим швидше
/// клієнт здається, щоб Aggregator повернув часткову відповідь замість довгого очікування.
/// Обмеження Polly: SamplingDuration ≥ 2 × AttemptTimeout, TotalTimeout має вміщувати хоча б одну спробу.
/// </summary>
public sealed record ResilienceProfile(
    string Name,
    int MaxRetryAttempts,
    TimeSpan RetryDelay,
    double FailureRatio,
    int MinimumThroughput,
    TimeSpan SamplingDuration,
    TimeSpan BreakDuration,
    TimeSpan AttemptTimeout,
    TimeSpan TotalTimeout)
{
    /// <summary>
    /// Критичний сервіс (Каталог): без довідника навичок картку зібрати неможливо, тому повторів більше, а
    /// circuit breaker чутливіший (розмикається вже за 30 % збоїв), щоб швидко припинити марні виклики.
    /// MinimumThroughput = 10 — навчальний стенд має малий трафік; за стандартних 100 запитів ланцюг не розімкнувся б.
    /// </summary>
    public static ResilienceProfile Critical { get; } = new(
        "critical", MaxRetryAttempts: 4, RetryDelay: TimeSpan.FromMilliseconds(300),
        FailureRatio: 0.3, MinimumThroughput: 10,
        SamplingDuration: TimeSpan.FromSeconds(30), BreakDuration: TimeSpan.FromSeconds(10),
        AttemptTimeout: TimeSpan.FromSeconds(3), TotalTimeout: TimeSpan.FromSeconds(12));

    /// <summary>
    /// Некритичний сервіс (UserSkills): без нього Aggregator віддасть часткову відповідь, тому один–два повтори,
    /// коротші таймаути й вища толерантність до збоїв (розмикання за 50 %).
    /// </summary>
    public static ResilienceProfile NonCritical { get; } = new(
        "non-critical", MaxRetryAttempts: 2, RetryDelay: TimeSpan.FromMilliseconds(200),
        FailureRatio: 0.5, MinimumThroughput: 10,
        SamplingDuration: TimeSpan.FromSeconds(20), BreakDuration: TimeSpan.FromSeconds(15),
        AttemptTimeout: TimeSpan.FromSeconds(2), TotalTimeout: TimeSpan.FromSeconds(5));

    /// <summary>
    /// Сервіс «за можливості» (Matching: лише статистика): один повтор, найкоротші таймаути й найвищий поріг
    /// розмикання (70 %) — швидко здатися й не гальмувати відповідь.
    /// </summary>
    public static ResilienceProfile BestEffort { get; } = new(
        "best-effort", MaxRetryAttempts: 1, RetryDelay: TimeSpan.FromMilliseconds(200),
        FailureRatio: 0.7, MinimumThroughput: 10,
        SamplingDuration: TimeSpan.FromSeconds(20), BreakDuration: TimeSpan.FromSeconds(20),
        AttemptTimeout: TimeSpan.FromMilliseconds(1500), TotalTimeout: TimeSpan.FromSeconds(3));
}
