using Microsoft.EntityFrameworkCore;
using MiniERP.ApplicationLayer.Interfaces;
using MiniERP.Infrastructure.Data;
using MiniERP.Domain;

namespace MiniERP.Infrastructure.Repositories
{
    public class Repository<T> : IRepository<T> where T : class
    {
        protected readonly ApplicationDbContext _context;
        protected readonly DbSet<T> _dbSet;

        public Repository(ApplicationDbContext context)
        {
            _context = context;
            _dbSet = context.Set<T>();
        }

        public virtual async Task<IEnumerable<T>> GetAllAsync()
            => await _dbSet.AsNoTracking().ToListAsync();

        public virtual async Task<T?> GetByIdAsync(int id)
            => await _dbSet.FindAsync(id);

        public virtual async Task<T> AddAsync(T entity)
        {
            await using var transaction = entity is Contract or PackingList && _context.Database.CurrentTransaction is null
                ? await _context.Database.BeginTransactionAsync() : null;
            if (entity is ICompanySnapshotDocument document)
                await new CompanySnapshotStore(_context).CaptureNewAsync(document);
            await _dbSet.AddAsync(entity);
            await _context.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
            return entity;
        }

        public virtual async Task UpdateAsync(T entity)
            => await _context.SaveChangesAsync();

        public virtual async Task DeleteAsync(int id)
        {
            var entity = await GetByIdAsync(id);
            if (entity != null)
            {
                _dbSet.Remove(entity);
                await _context.SaveChangesAsync();
            }
        }

        public virtual async Task<bool> ExistsAsync(int id)
        {
            var entity = await GetByIdAsync(id);
            return entity != null;
        }
    }
}

