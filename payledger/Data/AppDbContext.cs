using Microsoft.EntityFrameworkCore;
using payledger.Models;

namespace payledger.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>()
            .HasIndex(order => order.IdempotencyKey)
            .IsUnique();

        modelBuilder.Entity<Order>()
            .Property(order => order.Currency)
            .HasMaxLength(3)
            .IsRequired();

        modelBuilder.Entity<Order>()
            .Property(order => order.IdempotencyKey)
            .HasMaxLength(100)
            .IsRequired();

        modelBuilder.Entity<Order>()
            .Property(order => order.Status)
            .HasConversion<string>()
            .HasMaxLength(30)
            .IsRequired();

        modelBuilder.Entity<Payment>()
            .HasIndex(payment => payment.OrderId);

        modelBuilder.Entity<Payment>()
            .Property(payment => payment.Status)
            .HasMaxLength(30)
            .IsRequired();

        modelBuilder.Entity<Payment>()
            .Property(payment => payment.GatewayPaymentId)
            .HasMaxLength(100);

        modelBuilder.Entity<WebhookEvent>()
            .HasIndex(webhookEvent => webhookEvent.EventId)
            .IsUnique();

        modelBuilder.Entity<WebhookEvent>()
            .Property(webhookEvent => webhookEvent.EventId)
            .HasMaxLength(150)
            .IsRequired();

        modelBuilder.Entity<WebhookEvent>()
            .Property(webhookEvent => webhookEvent.EventType)
            .HasMaxLength(100)
            .IsRequired();

        modelBuilder.Entity<WebhookEvent>()
            .Property(webhookEvent => webhookEvent.GatewayPaymentId)
            .HasMaxLength(100)
            .IsRequired();
    }
}