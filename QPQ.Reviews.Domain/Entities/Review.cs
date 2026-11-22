using QPQ.Reviews.Domain.Common;
using QPQ.Reviews.Domain.ValueObjects;
using System;
using System.Collections.Generic;

namespace QPQ.Reviews.Domain.Entities;

public class Review : BaseEntity
{
    public string ProductId { get; private set; }
    public string SkillName { get; private set; } = string.Empty;
    public Author Author { get; private set; }
    public int Rating { get; set; }
    public string Comment { get; set; }

    private readonly List<string> _tags = new();
    public IReadOnlyCollection<string> Tags => _tags.AsReadOnly();

    public Review(string productId, Author author, int rating, string comment, string skillName = "")
    {
        if (rating < 1 || rating > 5)
            throw new ArgumentOutOfRangeException(nameof(rating), "–ейтинг маЇ бути в≥д 1 до 5.");

        ProductId = productId;
        SkillName = skillName ?? string.Empty;
        Author = author;
        Rating = rating;
        Comment = comment ?? string.Empty;
    }

    public void UpdateReview(string newComment, int newRating)
    {
        if (newRating < 1 || newRating > 5)
            throw new ArgumentOutOfRangeException(nameof(newRating), "–ейтинг маЇ бути в≥д 1 до 5.");

        Comment = newComment;
        Rating = newRating;

        Touch();
        BumpVersion();
    }

    public void UpdateSkillName(string newSkillName)
    {
        SkillName = newSkillName ?? string.Empty;
        Touch();
    }
}