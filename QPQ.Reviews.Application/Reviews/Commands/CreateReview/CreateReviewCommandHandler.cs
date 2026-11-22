using MediatR;
using Platform.EventBus;
using QPQ.Reviews.Application.Interfaces;
using QPQ.Reviews.Domain.Entities;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace QPQ.Reviews.Application.Reviews.Commands.CreateReview;

public class CreateReviewCommandHandler : IRequestHandler<CreateReviewCommand, string>
{
    private readonly IReviewRepository _repository;
    private readonly IReviewsMetrics _metrics;
    private readonly IEventPublisher _publisher;

    public CreateReviewCommandHandler(
        IReviewRepository repository,
        IReviewsMetrics metrics,
        IEventPublisher publisher)
    {
        _repository = repository;
        _metrics = metrics;
        _publisher = publisher;
    }

    public async Task<string> Handle(CreateReviewCommand request, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        _metrics.IncrementActiveOperations();

        try
        {
            var review = new Review(request.ProductId, request.Author, request.Rating, request.Comment);

            // 1) Спочатку зберігаємо в БД
            await _repository.AddAsync(review);

            // 2) Лише після успішного збереження публікуємо подію
            var reviewCreatedEvent = new ReviewCreatedEvent(
                review.Id.ToString(),
                review.ProductId,
                review.Author.Username,
                review.Rating)
            {
                CorrelationId = Activity.Current?.TraceId.ToString()
            };

            await _publisher.PublishAsync(
                reviewCreatedEvent,
                RabbitMqTopology.ReviewsExchange,
                "review.created",
                cancellationToken);

            _metrics.ReviewCreated(request.Rating);
            _metrics.RecordDuration("create", success: true, sw.Elapsed.TotalMilliseconds);

            return review.Id.ToString();
        }
        catch
        {
            _metrics.RecordDuration("create", success: false, sw.Elapsed.TotalMilliseconds);
            throw;
        }
        finally
        {
            _metrics.DecrementActiveOperations();
        }
    }
}