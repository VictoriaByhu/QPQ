namespace Platform.ServiceDefaults.Resilience;

/// <summary>
/// Набір параметрів Standard Resilience Handler для одного клієнта. Профіль відображає критичність сервісу:
/// чим важливіший сервіс, тим більше повторів і чутливіший circuit breaker; чим менш важливий — тим швидше
/// клієнт здається, щоб Aggregator повернув часткову відповідь замість довгого очікування.
/// Обмеження Polly: SamplingDuration ≥ 2 × AttemptTimeout. Загальний таймаут має вміщувати ВСІ спроби разом із затримками:
/// TotalTimeout ≥ AttemptTimeout × (MaxRetryAttempts + 1) + сума затримок, інакше останні повтори обриваються зовнішнім
/// таймаутом, не потрапляють у вибірку circuit breaker, і ланцюг ніколи не розмикається.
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
    /// MinimumThroughput = 6 — навчальний стенд має малий трафік; за стандартних 100 запитів ланцюг не розімкнувся б.
    /// </summary>
    public static ResilienceProfile Critical { get; } = new(
        "critical", MaxRetryAttempts: 3, RetryDelay: TimeSpan.FromMilliseconds(300),
        FailureRatio: 0.3, MinimumThroughput: 6,
        SamplingDuration: TimeSpan.FromSeconds(30), BreakDuration: TimeSpan.FromSeconds(10),
        AttemptTimeout: TimeSpan.FromSeconds(2), TotalTimeout: TimeSpan.FromSeconds(11));   // 4 × 2 + 0,3 + 0,6 + 1,2 ≈ 10,1 c

    /// <summary>
    /// Некритичний сервіс (UserSkills): без нього Aggregator віддасть часткову відповідь, тому один–два повтори,
    /// коротші таймаути й вища толерантність до збоїв (розмикання за 50 %).
    /// </summary>
    public static ResilienceProfile NonCritical { get; } = new(
        "non-critical", MaxRetryAttempts: 2, RetryDelay: TimeSpan.FromMilliseconds(200),
        FailureRatio: 0.5, MinimumThroughput: 6,
        SamplingDuration: TimeSpan.FromSeconds(20), BreakDuration: TimeSpan.FromSeconds(15),
        AttemptTimeout: TimeSpan.FromMilliseconds(1500), TotalTimeout: TimeSpan.FromSeconds(6));   // 3 × 1,5 + 0,2 + 0,4 = 5,1 c

    /// <summary>
    /// Сервіс «за можливості» (Matching: лише статистика): один повтор, найкоротші таймаути й найвищий поріг
    /// розмикання (70 %) — швидко здатися й не гальмувати відповідь.
    /// </summary>
    public static ResilienceProfile BestEffort { get; } = new(
        "best-effort", MaxRetryAttempts: 1, RetryDelay: TimeSpan.FromMilliseconds(100),
        FailureRatio: 0.7, MinimumThroughput: 6,
        SamplingDuration: TimeSpan.FromSeconds(20), BreakDuration: TimeSpan.FromSeconds(20),
        AttemptTimeout: TimeSpan.FromSeconds(1), TotalTimeout: TimeSpan.FromMilliseconds(2500));   // 2 × 1 + 0,1 = 2,1 c
}
