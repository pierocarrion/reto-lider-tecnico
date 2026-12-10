using EventPlatform.Contracts;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NotificationService.Application;
using NotificationService.Domain;

namespace EventPlatform.UnitTests;

public class NotificationProcessorTests
{
    private readonly InMemoryJobRepository _repository = new();
    private readonly FakeEmailSender _email = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2027, 1, 10, 15, 0, 0, TimeSpan.Zero));

    private NotificationProcessor CreateSut()
        => new(_repository, _email, _clock, NullLogger<NotificationProcessor>.Instance);

    private static EventCreated NewMessage(Guid? messageId = null) => new(
        messageId ?? Guid.NewGuid(), Guid.NewGuid(), "Festival", DateTimeOffset.UtcNow, Guid.NewGuid(), 1,
        "Arena Lima", DateTimeOffset.UtcNow.AddDays(10), 2);

    [Fact]
    public async Task New_message_is_recorded_and_email_sent()
    {
        var message = NewMessage();

        var result = await CreateSut().ProcessAsync(message, CancellationToken.None);

        Assert.Equal(ProcessingResult.Sent, result);
        var job = Assert.Single(_repository.Jobs);
        Assert.Equal(NotificationStatus.Sent, job.Status);
        Assert.Equal(message.CorrelationId, job.CorrelationId);
        Assert.Equal(64, job.PayloadHash.Length);
        Assert.Equal(1, _email.SentCount);
    }

    [Fact]
    public async Task Same_message_twice_sends_only_one_email()
    {
        var message = NewMessage();
        var sut = CreateSut();

        await sut.ProcessAsync(message, CancellationToken.None);
        var second = await sut.ProcessAsync(message, CancellationToken.None);

        Assert.Equal(ProcessingResult.Duplicate, second);
        Assert.Single(_repository.Jobs);
        Assert.Equal(1, _email.SentCount);
    }

    [Fact]
    public async Task Concurrent_duplicate_detected_by_unique_index_is_discarded()
    {
        _repository.SimulateUniqueViolationOnNextInsert = true;

        var result = await CreateSut().ProcessAsync(NewMessage(), CancellationToken.None);

        Assert.Equal(ProcessingResult.Duplicate, result);
        Assert.Equal(0, _email.SentCount);
    }

    [Fact]
    public async Task Email_failure_registers_attempt_and_rethrows_for_broker_retry()
    {
        _email.FailuresBeforeSuccess = 1;
        var message = NewMessage();
        var sut = CreateSut();

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ProcessAsync(message, CancellationToken.None));
        var job = Assert.Single(_repository.Jobs);
        Assert.Equal(NotificationStatus.Pending, job.Status);
        Assert.Equal(1, job.Attempts);

        // Reintento del broker: ahora el envío funciona y no se crea un segundo registro
        await sut.ProcessAsync(message, CancellationToken.None);
        Assert.Equal(NotificationStatus.Sent, Assert.Single(_repository.Jobs).Status);
        Assert.Equal(2, job.Attempts);
    }

    [Fact]
    public async Task Exhausted_retries_mark_job_as_failed()
    {
        _email.FailuresBeforeSuccess = int.MaxValue;
        var message = NewMessage();
        var sut = CreateSut();
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.ProcessAsync(message, CancellationToken.None));

        await sut.MarkFailedAsync(message.MessageId, "Reintentos agotados", CancellationToken.None);

        Assert.Equal(NotificationStatus.Failed, Assert.Single(_repository.Jobs).Status);
    }

    private sealed class InMemoryJobRepository : INotificationJobRepository
    {
        public List<NotificationJob> Jobs { get; } = [];
        private readonly List<NotificationJob> _pending = [];
        public bool SimulateUniqueViolationOnNextInsert { get; set; }

        public Task<NotificationJob?> GetByMessageIdAsync(Guid messageId, CancellationToken ct)
            => Task.FromResult(Jobs.FirstOrDefault(j => j.MessageId == messageId));

        public void Add(NotificationJob job) => _pending.Add(job);

        public Task<IReadOnlyList<NotificationJob>> ListRecentAsync(int max, CancellationToken ct)
            => Task.FromResult<IReadOnlyList<NotificationJob>>(Jobs.Take(max).ToList());

        public Task SaveChangesAsync(CancellationToken ct)
        {
            if (_pending.Count > 0 && SimulateUniqueViolationOnNextInsert)
            {
                SimulateUniqueViolationOnNextInsert = false;
                var id = _pending[0].MessageId;
                _pending.Clear();
                throw new DuplicateMessageException(id);
            }
            Jobs.AddRange(_pending);
            _pending.Clear();
            return Task.CompletedTask;
        }
    }

    private sealed class FakeEmailSender : IEmailSender
    {
        public int SentCount { get; private set; }
        public int FailuresBeforeSuccess { get; set; }

        public Task SendAsync(EmailMessage message, CancellationToken ct)
        {
            if (FailuresBeforeSuccess > 0)
            {
                FailuresBeforeSuccess--;
                throw new InvalidOperationException("SMTP no disponible");
            }
            SentCount++;
            return Task.CompletedTask;
        }
    }
}
