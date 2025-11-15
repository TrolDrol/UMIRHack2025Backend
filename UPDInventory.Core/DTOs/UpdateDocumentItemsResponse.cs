using UPDInventory.Core.Entities;
using System.Collections.Generic;
using System.Linq;

namespace UPDInventory.Core.DTOs
{
    public class UpdateDocumentItemsResponse
    {
        public Document Document { get; set; }
        public int UpdatedItemsCount { get; set; }
        public int AddedItemsCount { get; set; }
        public int RemovedItemsCount { get; set; }
        public List<CreatedProductInfo> CreatedProducts { get; set; } = new();
        public bool HasCreatedProducts => CreatedProducts.Any();
    }

    public class CreatedProductInfo
    {
		public int OriginalRequestedId { get; set; }
		public int CreatedProductId { get; set; }
		public string ProductName { get; set; }
		public string? ProductBarcode { get; set; }
		public string? ProductDescription { get; set; }
		public string? Unit { get; set; }
    }
}