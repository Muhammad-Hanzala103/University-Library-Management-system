using System.Linq;
using KicsitLibrary.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace KicsitLibrary.Data
{
    public static class TrackedUpdate
    {
        /// <summary>
        /// Marks a record as changed. Lists are read without tracking, so the context may already track
        /// another instance of the same record, for example right after it was added. In that case the
        /// values are copied, because attaching a second instance is not allowed.
        /// </summary>
        public static void UpdateRecord<TEntity>(this DbContext context, TEntity entity)
            where TEntity : EntityBase
        {
            var tracked = context.Set<TEntity>().Local.FirstOrDefault(item => item.Id == entity.Id);
            if (tracked == null || ReferenceEquals(tracked, entity))
            {
                context.Set<TEntity>().Update(entity);
            }
            else
            {
                context.Entry(tracked).CurrentValues.SetValues(entity);
            }
        }
    }
}
