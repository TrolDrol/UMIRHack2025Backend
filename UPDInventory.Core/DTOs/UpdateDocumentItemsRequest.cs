using System.Collections.Generic;

namespace UPDInventory.Core.DTOs
{
    public class UpdateDocumentItemsRequest
    {
        public List<DocumentItemDto> Items { get; set; } = new();
        public List<NewDocumentItemDto> NewItems { get; set; } = new();
        public List<int> RemovedItemIds { get; set; } = new();
    }

    public class DocumentItemDto
    {
        public int Id { get; set; }
        public double QuantityActual { get; set; }
        public double QuantityExpected { get; set; }
    }

	public class NewDocumentItemDto
	{
		public int ProductId { get; set; }
		public double QuantityExpected { get; set; }
		public double QuantityActual { get; set; }
		public string? ProductName { get; set; }
		public string? ProductBarcode { get; set; }
		public string? ProductDescription { get; set; }
		public string? Unit { get; set; }
	}

	public class MissingProductInfo
    {
        public int RequestedProductId { get; set; }
        public double QuantityExpected { get; set; }
        public double QuantityActual { get; set; }
        public int DocumentItemId { get; set; }
    }
}