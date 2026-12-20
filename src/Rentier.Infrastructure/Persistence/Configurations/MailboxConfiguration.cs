using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rentier.Domain.Entities;
using Rentier.Domain.ValueObjects;

namespace Rentier.Infrastructure.Persistence.Configurations;

public sealed class MailboxConfiguration : IEntityTypeConfiguration<Mailbox>
{
    public void Configure(EntityTypeBuilder<Mailbox> builder)
    {
        builder.ToTable("Mailboxes");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Host).IsRequired().HasMaxLength(253);
        builder.Property(m => m.Port).IsRequired();
        builder.Property(m => m.Username).IsRequired().HasMaxLength(320);

        builder.Ignore(m => m.Cursor);

        builder.Property<DateOnly?>("_cursorDate")
            .HasField("_cursorDate")
            .UsePropertyAccessMode(Microsoft.EntityFrameworkCore.PropertyAccessMode.Field)
            .HasColumnName("Cursor_LastSyncDate")
            .IsRequired(false);

        builder.Property<long?>("_cursorUid")
            .HasField("_cursorUid")
            .UsePropertyAccessMode(Microsoft.EntityFrameworkCore.PropertyAccessMode.Field)
            .HasColumnName("Cursor_LastUid")
            .IsRequired(false);

        builder.Property<long?>("_cursorUidValidity")
            .HasField("_cursorUidValidity")
            .UsePropertyAccessMode(Microsoft.EntityFrameworkCore.PropertyAccessMode.Field)
            .HasColumnName("Cursor_UidValidity")
            .IsRequired(false);
    }
}
