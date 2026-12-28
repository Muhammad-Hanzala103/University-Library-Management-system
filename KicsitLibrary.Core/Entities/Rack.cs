using System.Collections.Generic;

namespace KicsitLibrary.Core.Entities
{
    public class Rack : EntityBase
    {
        public string Name { get; set; } = string.Empty;
        /// <summary>The library room or hall. The same rack number may exist once in every library.</summary>
        public string? LibraryName { get; set; }
        public string? Description { get; set; }

        public virtual ICollection<Shelf> Shelves { get; set; } = new List<Shelf>();
    }
}
