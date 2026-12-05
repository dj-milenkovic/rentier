using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Rentier.Domain.Entities;

namespace Rentier.Infrastructure.Persistence.Configurations;

internal sealed class HolidayImportedYearConfiguration : IEntityTypeConfiguration<HolidayImportedYear>
{
    public void Configure(EntityTypeBuilder<HolidayImportedYear> builder)
    {
        builder.ToTable("HolidayImportedYears");
        builder.HasKey(y => y.Year);
        builder.Property(y => y.Year).ValueGeneratedNever();
    }
}
